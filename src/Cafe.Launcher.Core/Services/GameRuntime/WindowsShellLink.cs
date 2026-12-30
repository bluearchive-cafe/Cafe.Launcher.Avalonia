using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>直接通过原生 COM ABI 写入 Windows Shell Link（.lnk 快捷方式），不依赖 COM 互操作 PIA。</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsShellLink
{
    private const uint ApartmentThreaded = 2;
    private const uint InProcessServer = 1;
    private const int ChangedApartmentMode = unchecked((int)0x80010106);

    // Windows SDK 中 IShellLinkW 与 IPersistFile 的虚函数表槽位索引（含继承自 IUnknown 的槽位）。
    private const int SetWorkingDirectorySlot = 9;
    private const int SetIconLocationSlot = 17;
    private const int SetPathSlot = 20;
    private const int SaveSlot = 6;

    private static readonly Guid ShellLinkClass = new("00021401-0000-0000-C000-000000000046");
    private static readonly Guid ShellLinkInterface = new("000214F9-0000-0000-C000-000000000046");
    private static readonly Guid PersistFileInterface = new("0000010B-0000-0000-C000-000000000046");

    public static void Save(string targetPath, string workingDirectory, string iconPath, string shortcutPath)
    {
        var initialization = CoInitializeEx(IntPtr.Zero, ApartmentThreaded);
        if (initialization != ChangedApartmentMode)
        {
            Marshal.ThrowExceptionForHR(initialization);
        }

        var shellLink = IntPtr.Zero;
        var persistFile = IntPtr.Zero;
        try
        {
            Marshal.ThrowExceptionForHR(CoCreateInstance(
                in ShellLinkClass, IntPtr.Zero, InProcessServer, in ShellLinkInterface, out shellLink));
            Marshal.ThrowExceptionForHR(GetMethod<SetString>(shellLink, SetPathSlot)(shellLink, targetPath));
            Marshal.ThrowExceptionForHR(GetMethod<SetString>(shellLink, SetWorkingDirectorySlot)(shellLink, workingDirectory));

            // 将图标固定指向游戏主可执行文件，而非加载器包装程序。
            Marshal.ThrowExceptionForHR(GetMethod<SetStringAndInt>(shellLink, SetIconLocationSlot)(shellLink, iconPath, 0));
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(shellLink, in PersistFileInterface, out persistFile));
            // IPersistFile::Save 的 fRemember 参数接收 Win32 BOOL。
            Marshal.ThrowExceptionForHR(GetMethod<SetStringAndInt>(persistFile, SaveSlot)(persistFile, shortcutPath, 1));
        }
        finally
        {
            if (persistFile != IntPtr.Zero)
            {
                _ = Marshal.Release(persistFile);
            }

            if (shellLink != IntPtr.Zero)
            {
                _ = Marshal.Release(shellLink);
            }

            // S_OK 与 S_FALSE 均需配对调用 CoUninitialize；RPC_E_CHANGED_MODE 保留调用方原有套间模式。
            if (initialization >= 0)
            {
                CoUninitialize();
            }
        }
    }

    private static T GetMethod<T>(IntPtr instance, int slot) where T : Delegate
    {
        var vtable = Marshal.ReadIntPtr(instance);
        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(vtable, slot * IntPtr.Size));
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetString(IntPtr instance, [MarshalAs(UnmanagedType.LPWStr)] string value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetStringAndInt(IntPtr instance, [MarshalAs(UnmanagedType.LPWStr)] string value, int argument);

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
}
