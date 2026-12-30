using System;
using System.Diagnostics;
using System.ComponentModel;
using System.IO;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// 统一的"用系统文件管理器打开本地目录"实现。此前 WindowChromeViewModel、
/// MainWindow 与 GameShortcutService 各自持有一份几乎相同的 Process.Start
/// 逻辑（仅 GameShortcutService 在 Windows 上显式使用 explorer.exe），现在全部
/// 经由本类型，平台差异只在一处维护。打开 URL 仍走 ExternalLinkService 的
/// scheme 白名单，二者职责不同。
/// </summary>
public static class ShellFolderOpener
{
    /// <summary>
    /// 在操作系统文件管理器中打开指定目录。Windows 上固定使用 explorer.exe，确保不受默认
    /// 处理程序注册影响；其他平台直接将路径交由系统 Shell 打开。返回进程是否成功启动；
    /// 若系统缺少或无法启动文件管理器，返回 false 而不将异常抛出至 UI 调度器。
    /// </summary>
    public static bool OpenInFileManager(string directory) => OpenInFileManager(directory, Process.Start);

    /// <summary>测试接缝：在不修改 PATH 或实际启动文件管理器的前提下模拟 Shell 启动失败。</summary>
    internal static bool OpenInFileManager(string directory, Func<ProcessStartInfo, Process?> startProcess)
    {
        var startInfo = OperatingSystem.IsWindows()
            ? new ProcessStartInfo
            {
                FileName = "explorer.exe",
                ArgumentList = { directory },
                UseShellExecute = true
            }
            : new ProcessStartInfo
            {
                FileName = directory,
                UseShellExecute = true
            };

        try
        {
            using var process = startProcess(startInfo);
            return process is not null;
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException
            or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }
}
