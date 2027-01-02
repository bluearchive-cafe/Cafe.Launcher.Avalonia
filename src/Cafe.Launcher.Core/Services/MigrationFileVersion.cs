using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Cafe.Launcher.Core.Services;

/// <summary>只有文件标识和系统变更时间都可用时才能复用复制时的源文件摘要。修改时间可由用户恢复，单独使用不可靠。</summary>
internal readonly record struct MigrationFileVersion(ulong Volume, ulong Id, ulong High, long Change, uint Nanoseconds)
{
    public static MigrationFileVersion? Read(SafeFileHandle handle)
    {
        if (OperatingSystem.IsWindows())
        {
            // FILE_ID_INFO (18) 和 FILE_BASIC_INFO (0)。
            if (GetFileInformationByHandleEx(handle, 18, out FileId id, 24)
                && GetFileInformationByHandleEx(handle, 0, out BasicInfo info, 40)
                && info.ChangeTime > 0 && info.ChangeTime % TimeSpan.TicksPerSecond != 0)
                return new(id.Volume, id.Low, id.High, info.ChangeTime, 0);
        }
        else if (OperatingSystem.IsLinux())
        {
            // statx 的固定 ABI，AT_EMPTY_PATH 直接查询已打开的文件描述符。
            const uint fields = 0x100 | 0x80; // STATX_INO | STATX_CTIME
            try
            {
                if (Statx(handle, (byte)0, 0x1000, fields, out var stat) == 0
                    && (stat.Mask & fields) == fields && stat.Nanoseconds != 0)
                    return new(stat.Device, stat.Inode, 0, stat.ChangeTime, stat.Nanoseconds);
            }
            catch (EntryPointNotFoundException) { } // 旧版 libc 回退到逐字节比较。
        }
        return null;
    }

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Stat
    {
        [FieldOffset(0)] public uint Mask;
        [FieldOffset(32)] public ulong Inode;
        [FieldOffset(96)] public long ChangeTime;
        [FieldOffset(104)] public uint Nanoseconds;
        [FieldOffset(136)] public ulong Device;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct FileId
    {
        [FieldOffset(0)] public ulong Volume;
        [FieldOffset(8)] public ulong Low;
        [FieldOffset(16)] public ulong High;
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct BasicInfo
    {
        [FieldOffset(24)] public long ChangeTime;
    }

    [DllImport("libc", EntryPoint = "statx", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Statx(SafeFileHandle file, in byte emptyPath, int flags, uint mask, out Stat stat);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out FileId id, int size);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out BasicInfo info, int size);
}
