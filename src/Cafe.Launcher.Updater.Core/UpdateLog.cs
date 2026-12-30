using System;
using System.IO;

namespace Cafe.Launcher.Updater.Core;

/// <summary>尽力而为的更新助手日志：同时输出到标准错误流与启动器指定的应用数据日志文件。</summary>
internal static class UpdateLog
{
    public static void Write(UpdaterArguments arguments, string message)
    {
        var line = $"{DateTimeOffset.Now:O} {message}";
        Console.Error.WriteLine(line);
        try
        {
            var directory = Path.GetDirectoryName(arguments.LogPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.AppendAllText(arguments.LogPath, line + Environment.NewLine);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 日志写入尽力而为，上方已输出到 stderr 作为兜底通道。
        }
    }
}
