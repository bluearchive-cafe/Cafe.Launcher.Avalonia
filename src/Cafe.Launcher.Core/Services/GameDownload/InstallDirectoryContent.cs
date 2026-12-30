using System;
using System.IO;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Core.Services.GameDownload;

/// <summary>
/// 判断安装目录是否包含现有条目的辅助类，用于决定全新安装前是否需要提示「目录中已有内容」。
/// 该提示仅在启动器未识别该安装且磁盘目录非空时触发。
/// </summary>
/// <remarks>
/// 仅检查首个条目即返回：安装目录可能包含数万个文件，无需完整枚举。
/// 目录不存在返回 <see langword="false"/>（全新安装的默认路径即如此）；
/// 目录存在但枚举失败时按「有内容」处理，宁可多提示也不误报为空目录。
/// </remarks>
public static class InstallDirectoryContent
{
    /// <summary>目录存在且至少有一个条目时为 true。</summary>
    public static bool HasEntries(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return false;
        }

        try
        {
            using var entries = Directory.EnumerateFileSystemEntries(path).GetEnumerator();
            return entries.MoveNext();
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
            return true;
        }
    }
}
