using System;
using System.IO;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// 查找可执行文件（如 <c>umu-run</c>）：优先采用显式配置的路径，否则扫描 <c>PATH</c> 环境变量。
/// </summary>
internal static class ExecutableLocator
{
    /// <summary>
    /// 返回首个存在的可执行文件路径；未找到时返回 <see langword="null"/>。
    /// 若指定了 <paramref name="explicitPath"/> 则优先使用；<paramref name="pathVariable"/>
    /// 用于覆盖 <c>PATH</c> 环境变量（便于测试注入）。
    /// </summary>
    public static string? FindInPath(string fileName, string? explicitPath = null, string? pathVariable = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return File.Exists(explicitPath) ? explicitPath : null;
        }

        var rawPath = pathVariable ?? Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return null;
        }

        foreach (var directory in rawPath.Split(
                     Path.PathSeparator,
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            var candidate = Path.Combine(directory, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
