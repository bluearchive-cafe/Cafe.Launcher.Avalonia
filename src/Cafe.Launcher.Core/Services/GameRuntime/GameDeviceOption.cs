using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameRuntime;

internal static class GameDeviceOption
{
    internal static string? ResolvePath(YostarGameProfile profile)
    {
        if (!OperatingSystem.IsWindows() || profile.DeviceOptionSegments is not { Length: > 0 } segments)
            return null;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.IsPathFullyQualified(home) ? Path.Combine([home, .. segments]) : null;
    }

    internal static async Task ApplyAsync(
        string path,
        string mode,
        (int Width, int Height)? windowSize = null,
        CancellationToken cancellationToken = default)
    {
        // 仅显式窗口化/全屏需要同步。跟随游戏、最大化与最小化沿用原有流程。
        if (mode is not (GameWindowModes.Windowed or GameWindowModes.Fullscreen) || !File.Exists(path))
            return;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var root = Path.GetPathRoot(path)!;
            var relative = Path.GetRelativePath(root, path);
            _ = GamePathValidator.GetSafeFilePath(root, relative);
            var typeInfo = CoreStorageJsonContext.Default.JsonObject;
            var before = File.GetLastWriteTimeUtc(path);
            var options = await AtomicJsonFileStore.ReadAsync(path, typeInfo, cancellationToken).ConfigureAwait(false);
            if (options?["ScreenModeType"] is not JsonValue current || !current.TryGetValue<int>(out var previous)
                || previous is not (0 or 1))
                return;

            var desired = mode == GameWindowModes.Fullscreen ? 0 : 1;
            var changed = previous != desired;
            if (changed) options["ScreenModeType"] = desired;

            // 保留游戏所选比例、窗口位置和其他偏好，只同步已存在的窗口尺寸。
            if (mode == GameWindowModes.Windowed && windowSize is { } size && options["windowRect"] is JsonObject rect
                && rect["m_Width"] is JsonValue width && width.TryGetValue<int>(out var w)
                && rect["m_Height"] is JsonValue height && height.TryGetValue<int>(out var h)
                && (w != size.Width || h != size.Height))
            {
                rect["m_Width"] = size.Width;
                rect["m_Height"] = size.Height;
                changed = true;
            }

            if (!changed || File.GetLastWriteTimeUtc(path) != before) return;
            _ = GamePathValidator.GetSafeFilePath(root, relative);
            await AtomicJsonFileStore.WriteAsync(path, options, typeInfo, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException
            or InvalidOperationException or ArgumentException)
        {
            // 缺失、不可写、链接或未知格式均回退到 Unity 启动参数，不阻断启动。
        }
    }
}
