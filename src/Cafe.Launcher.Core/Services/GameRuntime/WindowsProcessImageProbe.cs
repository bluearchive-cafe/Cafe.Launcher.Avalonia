using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>Windows 进程镜像路径探测：Win32 / NT 内核查询与 NT 设备路径映射，ProcessService 的 Windows 专用互操作层。</summary>
internal static class WindowsProcessImageProbe
{
    /// <summary>
    /// 为单次快照扫描构造镜像路径探测器，按单次扫描惰性缓存 Windows 盘符设备映射表，
    /// 避免多个受保护进程进入内核回退路径时重复枚举逻辑盘符与调用 <c>QueryDosDeviceW</c>。
    /// </summary>
    internal static Func<Process, ProcessImagePathProbe> CreateProber()
    {
        IReadOnlyList<(string Drive, string DevicePrefix)>? cachedDriveMappings = null;
        IReadOnlyList<(string Drive, string DevicePrefix)> GetDriveMappings() =>
            cachedDriveMappings ??= GetDriveDeviceMappings();
        return process => ProbeProcessImagePath(process, GetDriveMappings);
    }

    /// <summary>
    /// 仅在 Windows 上探测进程完整镜像路径：优先以最小查询权限调用 <c>QueryFullProcessImageNameW</c>；
    /// 句柄被拒绝时尝试通过 <c>NtQuerySystemInformation(SystemProcessIdInformation)</c> 从内核直接读取
    /// 镜像路径（不依赖 <c>OpenProcess</c>，可穿透句柄降权）；明确检测到进程已不存在或正在终止时返回
    /// <see cref="ProcessImagePathProbeStatus.ProcessExited"/>，其余不可读场景回退名字家族判据。
    /// 非 Windows 平台返回不可读（macOS 游戏运行于兼容层，镜像路径不在游戏目录内）。
    /// </summary>
    private static ProcessImagePathProbe ProbeProcessImagePath(
        Process process,
        Func<IReadOnlyList<(string Drive, string DevicePrefix)>> getDriveMappings)
    {
        if (!OperatingSystem.IsWindows())
        {
            return ProcessImagePathProbe.Unreadable();
        }

        var processId = ProcessMetadata.TryReadId(process);
        if (!processId.HasValue)
        {
            return ProcessImagePathProbe.ProcessExited();
        }

        var handle = OpenProcess(ProcessQueryLimitedInformation, bInheritHandle: false, processId.Value);
        if (handle == IntPtr.Zero)
        {
            var openError = Marshal.GetLastWin32Error();
            if (openError == ErrorInvalidParameter)
            {
                return ProcessImagePathProbe.ProcessExited();
            }

            if (openError == ErrorAccessDenied)
            {
                return ProbeProcessImagePathFromKernel(processId.Value, getDriveMappings);
            }

            return ProcessImagePathProbe.Unreadable();
        }

        try
        {
            var capacity = 512;
            while (capacity <= MaxWindowsImagePathCapacity)
            {
                var buffer = new char[capacity];
                var size = (uint)buffer.Length;
                if (QueryFullProcessImageNameW(handle, 0, buffer, ref size))
                {
                    return size > 0
                        ? ProcessImagePathProbe.Found(new string(buffer, 0, (int)size))
                        : ProcessImagePathProbe.Unreadable();
                }

                var queryError = Marshal.GetLastWin32Error();
                if (queryError == ErrorInsufficientBuffer)
                {
                    capacity *= 2;
                    continue;
                }

                if (queryError is ErrorGenFailure or ErrorPartialCopy && ProcessMetadata.TryHasExited(process))
                {
                    return ProcessImagePathProbe.ProcessExited();
                }

                return ProbeProcessImagePathFromKernel(processId.Value, getDriveMappings);
            }

            return ProcessImagePathProbe.Unreadable();
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    internal static ProcessImagePathProbe ProbeProcessImagePathFromKernel(
        int processId,
        Func<IReadOnlyList<(string Drive, string DevicePrefix)>> getDriveMappings)
    {
        var capacityBytes = 1024;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var buffer = Marshal.AllocHGlobal(capacityBytes);
            try
            {
                var info = new SystemProcessIdInformation
                {
                    ProcessId = new IntPtr(processId),
                    ImageName = new UnicodeString
                    {
                        Length = 0,
                        MaximumLength = (ushort)Math.Min(capacityBytes, ushort.MaxValue),
                        Buffer = buffer
                    }
                };

                var status = NtQuerySystemInformation(
                    SystemProcessIdInformationClass,
                    ref info,
                    Marshal.SizeOf<SystemProcessIdInformation>(),
                    out _);

                if (status == StatusInfoLengthMismatch && info.ImageName.MaximumLength > capacityBytes)
                {
                    capacityBytes = info.ImageName.MaximumLength;
                    continue;
                }

                if (status is StatusInvalidCid or StatusProcessIsTerminating)
                {
                    return ProcessImagePathProbe.ProcessExited();
                }

                if (status < 0 || info.ImageName.Length == 0)
                {
                    return ProcessImagePathProbe.Unreadable();
                }

                var ntPath = Marshal.PtrToStringUni(info.ImageName.Buffer, info.ImageName.Length / 2);
                if (string.IsNullOrWhiteSpace(ntPath))
                {
                    return ProcessImagePathProbe.Unreadable();
                }

                var dosPath = TryMapNtDevicePath(ntPath, getDriveMappings());
                return string.IsNullOrWhiteSpace(dosPath)
                    ? ProcessImagePathProbe.Unreadable()
                    : ProcessImagePathProbe.Found(dosPath);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return ProcessImagePathProbe.Unreadable();
    }

    /// <summary>将 Windows 内核 NT 设备路径（如 <c>\Device\HarddiskVolume3\...</c>）转换为盘符或 UNC 路径。</summary>
    internal static string? TryMapNtDevicePath(
        string? ntPath,
        IReadOnlyList<(string Drive, string DevicePrefix)> driveMappings)
    {
        if (string.IsNullOrWhiteSpace(ntPath))
        {
            return null;
        }

        if (ntPath.StartsWith(@"\Device\Mup\", StringComparison.OrdinalIgnoreCase))
        {
            return @"\\" + ntPath[12..];
        }

        if (ntPath.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            return ntPath[4..];
        }

        foreach (var (drive, devicePrefix) in driveMappings)
        {
            if (string.IsNullOrWhiteSpace(drive) || string.IsNullOrWhiteSpace(devicePrefix))
            {
                continue;
            }

            if (ntPath.Equals(devicePrefix, StringComparison.OrdinalIgnoreCase))
            {
                return drive;
            }

            if (ntPath.Length > devicePrefix.Length
                && ntPath.StartsWith(devicePrefix, StringComparison.OrdinalIgnoreCase)
                && ntPath[devicePrefix.Length] == '\\')
            {
                return drive + ntPath[devicePrefix.Length..];
            }
        }

        return null;
    }

    internal static IReadOnlyList<(string Drive, string DevicePrefix)> GetDriveDeviceMappings()
    {
        var mappings = new List<(string Drive, string DevicePrefix)>();
        foreach (var logicalDrive in Directory.GetLogicalDrives())
        {
            var drive = logicalDrive.TrimEnd('\\');
            if (drive.Length != 2 || drive[1] != ':')
            {
                continue;
            }

            var target = TryQueryDosDeviceTarget(drive);
            if (!string.IsNullOrWhiteSpace(target)
                && target.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase))
            {
                mappings.Add((drive, target.TrimEnd('\\')));
            }
        }

        return mappings;
    }

    /// <summary>Resolves a Windows <c>subst</c> drive to its underlying directory path.</summary>
    internal static string? TryExpandSubstPath(string path)
    {
        if (path.Length < 2 || path[1] != ':')
        {
            return null;
        }

        var drive = path[..2];
        var target = TryQueryDosDeviceTarget(drive);
        if (string.IsNullOrWhiteSpace(target) || !target.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            return null;
        }

        var mappedRoot = target[4..].TrimEnd('\\');
        return mappedRoot.Length == 0 ? null : mappedRoot + path[2..];
    }

    private static string? TryQueryDosDeviceTarget(string drive)
    {
        var buffer = new char[1024];
        var length = QueryDosDeviceW(drive, buffer, (uint)buffer.Length);
        if (length == 0)
        {
            return null;
        }

        var end = Array.IndexOf(buffer, '\0', 0, (int)Math.Min(length, (uint)buffer.Length));
        return end > 0 ? new string(buffer, 0, end) : null;
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ErrorAccessDenied = 5;
    private const int ErrorGenFailure = 31;
    private const int ErrorInvalidParameter = 87;
    private const int ErrorInsufficientBuffer = 122;
    private const int ErrorPartialCopy = 299;
    private const int MaxWindowsImagePathCapacity = 32768;
    private const int SystemProcessIdInformationClass = 0x58;
    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);
    private const int StatusInvalidCid = unchecked((int)0xC000000B);
    private const int StatusProcessIsTerminating = unchecked((int)0xC000010A);

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemProcessIdInformation
    {
        public IntPtr ProcessId;
        public UnicodeString ImageName;
    }

    // 经典 DllImport：不使用指针封送，允许项目保持 AllowUnsafeBlocks=false。
    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr OpenProcess(
        uint dwDesiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle,
        int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(
        IntPtr hProcess,
        uint dwFlags,
        [Out] char[] lpExeName,
        ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint QueryDosDeviceW(
        string lpDeviceName,
        [Out] char[] lpTargetPath,
        uint ucchMax);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtQuerySystemInformation(
        int systemInformationClass,
        ref SystemProcessIdInformation systemInformation,
        int systemInformationLength,
        out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}
