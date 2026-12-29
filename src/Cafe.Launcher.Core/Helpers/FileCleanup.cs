using System;
using System.IO;
using System.Linq;

namespace Cafe.Launcher.Core.Helpers;

/// <summary>
/// 清理路径上的尽力而为删除：文件或目录被并发读取、只读或已不存在都算预期结果。
/// 容忍集合来自 <see cref="StorageFailure.IsRecoverable"/>，不在这里另写一份。
/// </summary>
public static class FileCleanup
{
    /// <summary>尽力删除单个文件，忽略可恢复的文件系统失败。</summary>
    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
        }
    }

    /// <summary>
    /// 文件存在时尽力删除它；仅当文件原本存在且删除成功时返回 <see langword="true"/>，
    /// 不存在或遇到可恢复的文件系统失败时返回 <see langword="false"/>。
    /// </summary>
    public static bool TryDeleteIfExists(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
            return false;
        }
    }

    /// <summary>目录存在时尽力删除它，忽略可恢复的文件系统失败。</summary>
    public static void TryDeleteDirectory(string path, bool recursive = true)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        try
        {
            Directory.Delete(path, recursive);
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
        }
    }

    /// <summary>目录为空时尽力删除它，忽略可恢复的文件系统失败。</summary>
    public static void TryDeleteEmptyDirectory(string path)
    {
        try
        {
            if (!Directory.EnumerateFileSystemEntries(path).Any())
            {
                Directory.Delete(path);
            }
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
        }
    }
}
