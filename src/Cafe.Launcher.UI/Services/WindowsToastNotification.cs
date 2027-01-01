using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// Registers a per-user Start Menu shortcut with an AppUserModelID and sends a WinRT
/// toast through that identity, so Windows shows Cafe Launcher's name and icon rather
/// than the PowerShell host's.
/// </summary>
internal static class WindowsToastNotification
{
    private const string AppUserModelId = "Cafe.Launcher";
    private const string ToastScript = """
        $ErrorActionPreference = 'Stop'
        [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] | Out-Null
        [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime] | Out-Null
        $xml = New-Object Windows.Data.Xml.Dom.XmlDocument
        $xml.LoadXml((Get-Content -LiteralPath $env:CAFE_MAINT_TOAST_XML_PATH -Raw -Encoding UTF8))
        $toast = New-Object Windows.UI.Notifications.ToastNotification $xml
        [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($env:CAFE_MAINT_AUMID).Show($toast)
        """;

    private const uint ApartmentThreaded = 2;
    private const uint InProcessServer = 1;
    private const uint GpsReadWrite = 2;
    private const int ChangedApartmentMode = unchecked((int)0x80010106);
    private const int SetWorkingDirectorySlot = 9;
    private const int SetIconLocationSlot = 17;
    private const int SetPathSlot = 20;
    private const int SaveSlot = 6;
    private const int SetValueSlot = 6;
    private const int CommitSlot = 7;
    private const ushort VariantLpWStr = 31;

    private static readonly Guid ShellLinkClass = new("00021401-0000-0000-C000-000000000046");
    private static readonly Guid ShellLinkInterface = new("000214F9-0000-0000-C000-000000000046");
    private static readonly Guid PersistFileInterface = new("0000010B-0000-0000-C000-000000000046");
    private static readonly Guid PropertyStoreInterface = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
    private static readonly Guid AppUserModelFormatId = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

    public static bool TryShow(MaintenanceNotificationPayload payload)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var executable = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable)) return false;
            EnsureShortcut(executable, string.IsNullOrWhiteSpace(payload.Icon) ? executable : payload.Icon);
            var xml = BuildToastXml(payload.Title, payload.Message);
            var xmlPath = Path.Combine(Path.GetTempPath(), $"cafe-maint-toast-{Guid.NewGuid():N}.xml");
            File.WriteAllText(xmlPath, xml, new UTF8Encoding(false));
            try
            {
                foreach (var shell in new[] { "powershell.exe", "pwsh.exe" })
                {
                    var start = new ProcessStartInfo
                    {
                        FileName = shell,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    start.ArgumentList.Add("-NoProfile");
                    start.ArgumentList.Add("-NonInteractive");
                    start.ArgumentList.Add("-WindowStyle");
                    start.ArgumentList.Add("Hidden");
                    start.ArgumentList.Add("-Command");
                    start.ArgumentList.Add(ToastScript);
                    start.Environment["CAFE_MAINT_TOAST_XML_PATH"] = xmlPath;
                    start.Environment["CAFE_MAINT_AUMID"] = AppUserModelId;
                    if (MaintenanceNotificationHost.TryRunProcess(start, 15000)) return true;
                }
                return false;
            }
            finally
            {
                try { if (File.Exists(xmlPath)) File.Delete(xmlPath); } catch (IOException) { }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Windows toast failed: {ex}");
            return false;
        }
    }

    private static string BuildToastXml(string title, string message)
    {
        var safeTitle = SecurityElement.Escape(title) ?? "";
        var safeMessage = SecurityElement.Escape(message) ?? "";
        return $"<?xml version=\"1.0\" encoding=\"utf-8\"?><toast><visual><binding template=\"ToastGeneric\"><text>{safeTitle}</text><text>{safeMessage}</text></binding></visual></toast>";
    }

    private static void EnsureShortcut(string executable, string iconPath)
    {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        if (string.IsNullOrWhiteSpace(programs))
            programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Microsoft", "Windows", "Start Menu", "Programs");
        var directory = Path.Combine(programs, "Cafe Launcher");
        Directory.CreateDirectory(directory);
        var shortcutPath = Path.Combine(directory, "Cafe Launcher.lnk");

        var initialization = CoInitializeEx(IntPtr.Zero, ApartmentThreaded);
        if (initialization != ChangedApartmentMode) Marshal.ThrowExceptionForHR(initialization);
        try
        {
            CreateShortcut(executable, iconPath, shortcutPath);
            SetAppUserModelId(shortcutPath);
        }
        finally
        {
            if (initialization >= 0) CoUninitialize();
        }
    }

    private static void CreateShortcut(string executable, string iconPath, string shortcutPath)
    {
        var shellLink = IntPtr.Zero;
        var persistFile = IntPtr.Zero;
        try
        {
            Marshal.ThrowExceptionForHR(CoCreateInstance(
                in ShellLinkClass, IntPtr.Zero, InProcessServer, in ShellLinkInterface, out shellLink));
            Marshal.ThrowExceptionForHR(GetMethod<SetString>(shellLink, SetPathSlot)(shellLink, executable));
            Marshal.ThrowExceptionForHR(GetMethod<SetString>(shellLink, SetWorkingDirectorySlot)(shellLink,
                Path.GetDirectoryName(executable) ?? ""));
            Marshal.ThrowExceptionForHR(GetMethod<SetStringAndInt>(shellLink, SetIconLocationSlot)(shellLink, iconPath, 0));
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(shellLink, in PersistFileInterface, out persistFile));
            Marshal.ThrowExceptionForHR(GetMethod<SetStringAndInt>(persistFile, SaveSlot)(persistFile, shortcutPath, 1));
        }
        finally
        {
            if (persistFile != IntPtr.Zero) _ = Marshal.Release(persistFile);
            if (shellLink != IntPtr.Zero) _ = Marshal.Release(shellLink);
        }
    }

    private static void SetAppUserModelId(string shortcutPath)
    {
        Marshal.ThrowExceptionForHR(SHGetPropertyStoreFromParsingName(shortcutPath, IntPtr.Zero, GpsReadWrite,
            in PropertyStoreInterface, out var store));
        try
        {
            var key = new PropertyKey(AppUserModelFormatId, 5);
            var value = Marshal.StringToCoTaskMemUni(AppUserModelId);
            try
            {
                var variant = new PropVariant { vt = VariantLpWStr, value1 = value };
                Marshal.ThrowExceptionForHR(GetMethod<SetPropertyValue>(store, SetValueSlot)(store, in key, in variant));
                Marshal.ThrowExceptionForHR(GetMethod<Commit>(store, CommitSlot)(store));
            }
            finally
            {
                Marshal.FreeCoTaskMem(value);
            }
        }
        finally
        {
            _ = Marshal.Release(store);
        }
    }

    private static T GetMethod<T>(IntPtr instance, int slot) where T : Delegate
    {
        var vtable = Marshal.ReadIntPtr(instance);
        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(vtable, slot * IntPtr.Size));
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey(Guid formatId, uint propertyId)
    {
        public readonly Guid FormatId = formatId;
        public readonly uint PropertyId = propertyId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort vt;
        public ushort reserved1;
        public ushort reserved2;
        public ushort reserved3;
        public IntPtr value1;
        public IntPtr value2;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetString(IntPtr instance, [MarshalAs(UnmanagedType.LPWStr)] string value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetStringAndInt(IntPtr instance, [MarshalAs(UnmanagedType.LPWStr)] string value, int argument);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetPropertyValue(IntPtr instance, in PropertyKey key, in PropVariant value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Commit(IntPtr instance);

    [DllImport("ole32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CoInitializeEx(IntPtr reserved, uint coInit);

    [DllImport("ole32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void CoUninitialize();

    [DllImport("ole32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CoCreateInstance(
        in Guid classId, IntPtr outer, uint context, in Guid interfaceId, out IntPtr instance);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHGetPropertyStoreFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr bindContext, uint flags,
        in Guid interfaceId, out IntPtr store);
}
