using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// gsettings CLI 的唯一进程接缝：超时回收 + 输出捕获。GNOME 家族的设置存在 dconf，
/// 没有可读的稳定落盘文件，只能经 gsettings 读取；子进程生成不可在每次调用路径上
/// 重复，缓存策略由调用方自持（如 SystemAnimationSettingsProvider / SystemProxySettingsProvider）。
/// </summary>
internal static class GSettingsCli
{
    public const int DefaultTimeoutMilliseconds = 750;

    /// <summary>读取一个键的原始输出；gsettings 不存在、超时或失败时返回 null。</summary>
    public static string? Read(string schemaId, string key, int timeoutMilliseconds = DefaultTimeoutMilliseconds) =>
        ReadFromExecutable("gsettings", ["get", schemaId, key], timeoutMilliseconds);

    internal static string? ReadFromExecutable(
        string fileName,
        IReadOnlyList<string> arguments,
        int timeoutMilliseconds = DefaultTimeoutMilliseconds)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            // 输出固定为单个 GVariant 文本，不存在管道填满死锁；超时兜底回收，
            // 避免调用线程被挂住。
            if (!process.WaitForExit(timeoutMilliseconds))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException)
                {
                    // 超时进程可能在枚举/终止树期间自行退出，或树中某个进程拒绝终止；
                    // 回收兜底失败不改变本次读取按超时不可用处理的契约。
                }

                return null;
            }

            return process.StandardOutput.ReadToEnd();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            // gsettings 不存在（非 GLib 桌面）或管道异常：按不可用处理。
            return null;
        }
    }
}
