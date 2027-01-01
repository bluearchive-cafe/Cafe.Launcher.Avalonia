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
    internal static string UserPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "AppData", "LocalLow", "YostarJP", "BlueArchive", "DeviceOption");

    internal static async Task ApplyAsync(
        string path,
        string mode,
        (int Width, int Height)? windowSize = null,
        CancellationToken cancellationToken = default)
    {
        if (mode is not (GameWindowModes.Windowed or GameWindowModes.Fullscreen or GameWindowModes.Minimized) || !File.Exists(path))
        {
            return;
        }

        var typeInfo = CoreStorageJsonContext.Default.JsonObject;
        JsonObject? options;
        try
        {
            options = await AtomicJsonFileStore.ReadAsync(path, typeInfo, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            // Leave an unrecognized game file untouched.
            return;
        }

        if (options is null)
        {
            return;
        }

        // The game can restore windowRect after Unity has already created the initial window.
        // DeviceOption uses 0 for fullscreen and 1 for windowed.
        options["ScreenModeType"] = mode == GameWindowModes.Fullscreen ? 0 : 1;
        options["ScreenRatioType"] = 1;
        if (mode == GameWindowModes.Windowed && windowSize is { } size && options["windowRect"] is JsonObject rect)
        {
            rect["m_Width"] = size.Width;
            rect["m_Height"] = size.Height;
        }

        await AtomicJsonFileStore.WriteAsync(path, options, typeInfo, cancellationToken).ConfigureAwait(false);
    }
}
