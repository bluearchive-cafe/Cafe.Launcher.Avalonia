using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// 启动器全局设置（<c>settings.json</c>）与游戏专属设置（<c>games/&lt;gameId&gt;/settings.json</c>）
/// 的唯一读写入口：信号量串行化读写、原子写盘、未知/非法字段经 <c>NormalizeSettings</c> 兜底。
/// 任一文件遇到结构非法或单字段类型不匹配时降级为默认值并各自备份原文件，入口本身不抛异常。
/// 写入在生产代码里只由 <see cref="ISavedSettingsWriter"/> 调用。
/// </summary>
internal sealed class LauncherSettingsService : ILauncherSettingsService, IDisposable
{
    private readonly SemaphoreSlim writeLock = new(1, 1);
    private readonly Lock snapshotLock = new();
    private readonly LauncherDataRoot dataRoot;
    private readonly ILauncherDiagnostics? diagnostics;
    private readonly LauncherBuildIdentity? buildIdentity;
    private readonly Func<bool> isLinuxPlatform;
    private readonly Func<bool> isWindowsPlatform;
    private LauncherSettings? cachedSnapshot;

    /// <summary>
    /// <paramref name="isLinuxPlatform"/> 与 <paramref name="isWindowsPlatform"/> 仅供测试注入平台判定；生产用运行时平台。
    /// <paramref name="buildIdentity"/> 决定首次落盘默认值的发布渠道（预发布→Beta）。
    /// </summary>
    public LauncherSettingsService(
        LauncherDataRoot dataRoot,
        ILauncherDiagnostics? diagnostics = null,
        Func<bool>? isLinuxPlatform = null,
        LauncherBuildIdentity? buildIdentity = null,
        Func<bool>? isWindowsPlatform = null)
    {
        ArgumentNullException.ThrowIfNull(dataRoot);
        this.dataRoot = dataRoot;
        this.diagnostics = diagnostics;
        this.buildIdentity = buildIdentity;
        this.isLinuxPlatform = isLinuxPlatform ?? OperatingSystem.IsLinux;
        this.isWindowsPlatform = isWindowsPlatform ?? OperatingSystem.IsWindows;
    }

    public string SettingsPath => dataRoot.SettingsPath;

    public string GameSettingsPath => dataRoot.GameSettingsPath;

    private string SettingsBackupPath => dataRoot.SettingsBackupPath;

    private string GameSettingsBackupPath => dataRoot.GameSettingsBackupPath;

    public async Task<LauncherSettings> ReadAsync(CancellationToken cancellationToken = default) =>
        (await ReadForEditingAsync(cancellationToken).ConfigureAwait(false)).Settings;

    public async Task<(LauncherSettings Settings, bool CanEdit)> ReadForEditingAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return (await ReadSnapshotAsync(useCache: false, cancellationToken).ConfigureAwait(false), true);
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
            // 临时不可读时沿用最后一次可靠快照。冷启动的临时默认值不能成为后续写入的基底。
            var snapshot = TryGetCachedSnapshot();
            if (diagnostics is not null)
            {
                await diagnostics.ErrorAsync("Settings", snapshot is null
                    ? "Reading settings failed; defaults were applied."
                    : "Reading settings failed; the last saved settings were retained.",
                    exception, CancellationToken.None).ConfigureAwait(false);
            }

            return (snapshot ?? CreateDefaultSettings(), snapshot is not null);
        }
    }

    /// <summary>局部写入只能从已保存的快照派生。首次读取失败时让写入方重试，避免覆盖尚未读到的设置。</summary>
    internal Task<LauncherSettings> GetSnapshotForUpdateAsync(CancellationToken cancellationToken) =>
        ReadSnapshotAsync(useCache: true, cancellationToken);

    private async Task<LauncherSettings> ReadSnapshotAsync(bool useCache, CancellationToken cancellationToken)
    {
        await writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (useCache && TryGetCachedSnapshot() is { } snapshot)
            {
                return snapshot;
            }

            var globalJson = await ReadOptionalTextAsync(SettingsPath, cancellationToken).ConfigureAwait(false);
            var gameJson = await ReadOptionalTextAsync(GameSettingsPath, cancellationToken).ConfigureAwait(false);
            var normalized = AssembleSettings(globalJson, gameJson, out var recoveries);

            if (diagnostics is not null)
            {
                foreach (var recovery in recoveries)
                {
                    await diagnostics.ErrorAsync(
                        "Settings",
                        recovery.RecoveryMessage!,
                        recovery.ParseError ?? new InvalidDataException(recovery.RecoveryMessage),
                        CancellationToken.None).ConfigureAwait(false);
                }
            }

            return CacheSnapshot(normalized);
        }
        finally
        {
            writeLock.Release();
        }
    }

    private static async Task<string?> ReadOptionalTextAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static string? ReadOptionalTextSync(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private LauncherSettings CreateDefaultSettings()
    {
        return LauncherSettings.CreateDefaults(buildIdentity);
    }

    /// <summary>
    /// 返回当前已保存设置的内存快照副本。
    /// 若尚未经历异步读取或保存，则在首次访问时从全局与游戏设置文件惰性水合一次，
    /// 仅在文件缺失或不可读时回退默认值，保证无 UI 宿主同样读到真实配置。
    /// </summary>
    internal LauncherSettings GetSavedSnapshot()
    {
        if (TryGetCachedSnapshot() is { } snapshot)
        {
            return snapshot;
        }

        // 冷启动首次惰性水合经 writeLock 串行化，避免与并发 SaveAsync/ReadAsync 竞争磁盘文件；
        // 拿到锁后再次检查缓存，若并发异步路径已水合则直接复用，不再重复读盘。
        writeLock.Wait();
        try
        {
            if (TryGetCachedSnapshot() is { } loaded)
            {
                return loaded;
            }

            var globalJson = ReadOptionalTextSync(SettingsPath);
            var gameJson = ReadOptionalTextSync(GameSettingsPath);
            return CacheSnapshot(AssembleSettings(globalJson, gameJson, out _));
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
            return CreateDefaultSettings();
        }
        finally
        {
            writeLock.Release();
        }
    }

    private LauncherSettings AssembleSettings(
        string? globalJson,
        string? gameJson,
        out List<DocumentReadOutcome> recoveries)
    {
        var settings = CreateDefaultSettings();
        recoveries = [];

        if (globalJson is not null)
        {
            var outcome = ReadAndRecoverDocument(
                globalJson,
                SettingsPath,
                SettingsBackupPath,
                LauncherPaths.LauncherSettingsFileName,
                GlobalSettingsDocument.CurrentSchemaVersion,
                CoreCamelStorageJsonContext.Default.GlobalSettingsDocument,
                doc => doc.ApplyTo(settings));
            if (outcome.RecoveryMessage is not null)
            {
                recoveries.Add(outcome);
            }
        }

        if (gameJson is not null)
        {
            var outcome = ReadAndRecoverDocument(
                gameJson,
                GameSettingsPath,
                GameSettingsBackupPath,
                $"games/{dataRoot.GameId}/{LauncherPaths.LauncherSettingsFileName}",
                GameSettingsDocument.CurrentSchemaVersion,
                CoreCamelStorageJsonContext.Default.GameSettingsDocument,
                doc => doc.ApplyTo(settings));
            if (outcome.RecoveryMessage is not null)
            {
                recoveries.Add(outcome);
            }
        }

        return NormalizeSettings(settings);
    }

    private LauncherSettings? TryGetCachedSnapshot()
    {
        lock (snapshotLock)
        {
            return cachedSnapshot?.DeepClone();
        }
    }

    private LauncherSettings CacheSnapshot(LauncherSettings settings)
    {
        lock (snapshotLock)
        {
            cachedSnapshot = settings.DeepClone();
        }

        return settings;
    }

    /// <summary>两种读取入口都在持有 writeLock 时先备份损坏的原文件，再发布可供写入的快照。</summary>
    private static DocumentReadOutcome ReadAndRecoverDocument<TDocument>(
        string json,
        string sourcePath,
        string backupPath,
        string displayName,
        int expectedSchemaVersion,
        JsonTypeInfo<TDocument> typeInfo,
        Action<TDocument> apply)
        where TDocument : class
    {
        DocumentReadOutcome outcome;
        try
        {
            outcome = ParseDocument(json, displayName, expectedSchemaVersion, typeInfo, apply);
        }
        catch (JsonException exception)
        {
            outcome = new DocumentReadOutcome(displayName, [], "contains invalid JSON", exception);
        }

        if (outcome.StructureProblem is not null || outcome.DegradedFields.Count > 0)
        {
            CopyFileToBackup(sourcePath, backupPath);
        }

        return outcome;
    }

    /// <summary>
    /// 读取 JSON 设置文档，避免单个非法字段导致整份文件作废：
    /// 根节点非对象或 <c>schemaVersion</c> 不受支持时整体回退默认值（并先备份原文件）；
    /// 若仅某个字段类型不匹配，则移除最具体的属性路径，使同级有效字段得以保留。
    /// </summary>
    private static DocumentReadOutcome ParseDocument<TDocument>(
        string json,
        string displayName,
        int expectedSchemaVersion,
        JsonTypeInfo<TDocument> typeInfo,
        Action<TDocument> apply)
        where TDocument : class
    {
        var node = JsonNode.Parse(json);
        if (node is not JsonObject root)
        {
            return new DocumentReadOutcome(
                displayName,
                [],
                $"root is {DescribeRootKind(node)} instead of an object");
        }

        if (!HasExpectedSchemaVersion(root, expectedSchemaVersion, out var actualVersionDescription))
        {
            return new DocumentReadOutcome(
                displayName,
                [],
                $"has unsupported schemaVersion ({actualVersionDescription})");
        }

        var degradedFields = new List<string>();
        while (true)
        {
            TDocument? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize(root, typeInfo);
            }
            catch (JsonException exception)
            {
                if (!TryRemoveFaultyProperty(root, exception.Path, out var removedPath))
                {
                    return new DocumentReadOutcome(
                        displayName,
                        degradedFields,
                        "contains a value that cannot be attributed to a single setting");
                }

                degradedFields.Add(removedPath);
                continue;
            }

            if (parsed is null)
            {
                return new DocumentReadOutcome(
                    displayName,
                    degradedFields,
                    "did not deserialize to a settings object");
            }

            apply(parsed);
            return new DocumentReadOutcome(displayName, degradedFields, null);
        }
    }

    /// <summary>
    /// 沿 <see cref="JsonException.Path"/> 定位并移除异常属性（例如
    /// <c>$.appearance.themeColorPalette[0]</c> 会从 <c>appearance</c> 中移除
    /// <c>themeColorPalette</c>），使非法叶节点仅重置对应设置，而同组其他设置保持不变。
    /// </summary>
    private static bool TryRemoveFaultyProperty(JsonObject root, string? path, out string removedPath)
    {
        removedPath = string.Empty;
        if (string.IsNullOrEmpty(path) || !path.StartsWith("$.", StringComparison.Ordinal))
        {
            return false;
        }

        var segments = ParsePropertySegments(path.AsSpan(2));
        if (segments.Count == 0)
        {
            return false;
        }

        JsonObject current = root;
        for (var i = 0; i < segments.Count - 1; i++)
        {
            if (!current.TryGetPropertyValue(segments[i], out var next) || next is not JsonObject nextObject)
            {
                // 错误位于 segments[i] 的数组或非对象值内，直接移除 segments[i]。
                if (current.Remove(segments[i]))
                {
                    removedPath = string.Join('.', segments.Take(i + 1));
                    return true;
                }

                return false;
            }

            current = nextObject;
        }

        var leaf = segments[^1];
        if (current.Remove(leaf))
        {
            removedPath = string.Join('.', segments);
            return true;
        }

        return false;
    }

    private static List<string> ParsePropertySegments(ReadOnlySpan<char> path)
    {
        var segments = new List<string>();
        var index = 0;
        while (index < path.Length)
        {
            if (path[index] == '.')
            {
                index++;
                continue;
            }

            if (path[index] == '[')
            {
                // 遇到数组索引即停止：移除所属属性会整体重置该数组。
                break;
            }

            var start = index;
            while (index < path.Length && path[index] is not ('.' or '['))
            {
                index++;
            }

            if (index > start)
            {
                segments.Add(path[start..index].ToString());
            }
        }

        return segments;
    }

    private static string DescribeRootKind(JsonNode? node) =>
        node is null ? "null" : node.GetValueKind().ToString();

    private static bool HasExpectedSchemaVersion(
        JsonObject root,
        int expectedSchemaVersion,
        out string actualDescription)
    {
        if (!root.TryGetPropertyValue("schemaVersion", out var versionNode))
        {
            actualDescription = "missing";
            return false;
        }

        if (versionNode is JsonValue value
            && value.TryGetValue<int>(out var version)
            && version == expectedSchemaVersion)
        {
            actualDescription = string.Empty;
            return true;
        }

        actualDescription = versionNode is null ? "null" : versionNode.ToJsonString();
        return false;
    }

    /// <summary>
    /// 通过「先复制到临时文件再原子替换」将不可读文件备份到 <paramref name="backupPath"/>，
    /// 确保复制中断时不会留下半写入的备份文件。
    /// </summary>
    private static void CopyFileToBackup(string sourcePath, string backupPath)
    {
        var temporaryPath = $"{backupPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.Copy(sourcePath, temporaryPath);
            File.Move(temporaryPath, backupPath, overwrite: true);
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
            // 备份只是诊断线索：读不到原文件或写不进备份，都不能把可恢复的读取变成失败。
        }
        finally
        {
            FileCleanup.TryDelete(temporaryPath);
        }
    }

    private sealed record DocumentReadOutcome(
        string DisplayName,
        IReadOnlyList<string> DegradedFields,
        string? StructureProblem,
        Exception? ParseError = null)
    {
        public string? RecoveryMessage => StructureProblem is not null
            ? $"{DisplayName} {StructureProblem}; defaults were applied."
            : DegradedFields.Count > 0
                ? $"{DisplayName} contained invalid values for {string.Join(", ", DegradedFields)}; those values were reset to defaults."
                : null;
    }

    /// <summary>
    /// 将 <paramref name="settings"/> 同时写入全局设置文件与当前游戏的专属设置文件；
    /// 若写入游戏设置文件失败，则回滚全局设置文件，保证磁盘上两份文件状态一致。
    /// </summary>
    public async Task<LauncherSettings> SaveAsync(LauncherSettings settings, CancellationToken cancellationToken = default)
    {
        await writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var normalized = NormalizeSettings(settings);
            byte[]? previousGlobalBytes = null;
            var hadGlobalFile = File.Exists(SettingsPath);
            if (hadGlobalFile)
            {
                previousGlobalBytes = await File.ReadAllBytesAsync(SettingsPath, cancellationToken).ConfigureAwait(false);
            }

            await AtomicJsonFileStore.WriteAsync(
                SettingsPath,
                GlobalSettingsDocument.From(normalized),
                CoreCamelStorageJsonContext.Default.GlobalSettingsDocument,
                cancellationToken).ConfigureAwait(false);

            try
            {
                await AtomicJsonFileStore.WriteAsync(
                    GameSettingsPath,
                    GameSettingsDocument.From(normalized),
                    CoreCamelStorageJsonContext.Default.GameSettingsDocument,
                    cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                RollbackGlobalSettingsFile(hadGlobalFile, previousGlobalBytes);
                throw;
            }

            return CacheSnapshot(normalized);
        }
        finally
        {
            writeLock.Release();
        }
    }

    private void RollbackGlobalSettingsFile(bool hadGlobalFile, byte[]? previousGlobalBytes)
    {
        if (!hadGlobalFile)
        {
            FileCleanup.TryDelete(SettingsPath);
            return;
        }

        if (previousGlobalBytes is null)
        {
            return;
        }

        var temporaryPath = $"{SettingsPath}.{Guid.NewGuid():N}.rollback.tmp";
        try
        {
            File.WriteAllBytes(temporaryPath, previousGlobalBytes);
            File.Move(temporaryPath, SettingsPath, overwrite: true);
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
            // 尽力回滚，不掩盖原始保存失败异常。
        }
        finally
        {
            FileCleanup.TryDelete(temporaryPath);
        }
    }

    /// <summary>
    /// 将全部设置项规范化为合法值：非法项回退默认值，规范化颜色值、裁剪 UID 空白，并返回深拷贝副本。
    /// </summary>
    private LauncherSettings NormalizeSettings(LauncherSettings settings)
    {
        settings = settings.DeepClone();
        foreach (var (getter, setter, isValid, fallback) in SettingValidations)
        {
            var current = getter(settings);
            if (!isValid(current))
            {
                setter(settings, fallback);
            }
        }

        settings.CustomThemeColor = NormalizeColor(settings.CustomThemeColor);
        settings.ThemeColorPalette = (settings.ThemeColorPalette ?? [])
            .Select(TryNormalizeColor)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (settings.SelectedThemeColorPaletteIndex < 0
            || settings.SelectedThemeColorPaletteIndex >= settings.ThemeColorPalette.Count)
        {
            settings.SelectedThemeColorPaletteIndex = 0;
        }

        settings.BackgroundFillColor = NormalizeColor(settings.BackgroundFillColor);
        settings.BackgroundVideoVolume = Math.Clamp(settings.BackgroundVideoVolume, MinBackgroundVideoVolume, MaxBackgroundVideoVolume);
        settings.GamePath ??= "";
        settings.ResourcePanelUid = settings.ResourcePanelUid?.Trim() ?? "";

        settings.GameRuntime ??= new GameRuntimeSettings();
        settings.GameWindowWidth = GameWindowLaunchArguments.NormalizeDimension(
            settings.GameWindowWidth, GameWindowLaunchArguments.MinWidth, GameWindowLaunchArguments.MaxWidth, GameWindowLaunchArguments.DefaultWidth);
        settings.GameWindowHeight = GameWindowLaunchArguments.NormalizeDimension(
            settings.GameWindowHeight, GameWindowLaunchArguments.MinHeight, GameWindowLaunchArguments.MaxHeight, GameWindowLaunchArguments.DefaultHeight);
        // 最大化/最小化依赖 Windows 窗口 API；其他平台回退到跟随游戏设置，避免只追加窗口化参数却不调整窗口。
        if (!isWindowsPlatform()
            && settings.GameWindowMode is GameWindowModes.Maximized or GameWindowModes.Minimized)
        {
            settings.GameWindowMode = GameWindowModes.Default;
        }
        // Linux 不支持原生运行；若持久化文件里残留 "native"（旧配置或手工编辑），
        // 会导致运行器下拉框无匹配项，因此统一规范化为 Auto。
        settings.GameRuntime.Runner = settings.GameRuntime.Runner switch
        {
            GameRuntimeRunners.Native when isLinuxPlatform() => GameRuntimeRunners.Auto,
            GameRuntimeRunners.Native => GameRuntimeRunners.Native,
            GameRuntimeRunners.Umu => GameRuntimeRunners.Umu,
            GameRuntimeRunners.Wine => GameRuntimeRunners.Wine,
            _ => GameRuntimeRunners.Auto
        };
        settings.GameRuntime.RunnerPath = NormalizeOptionalPath(settings.GameRuntime.RunnerPath);
        settings.GameRuntime.PrefixPath = NormalizeOptionalPath(settings.GameRuntime.PrefixPath);
        settings.GameRuntime.ProtonPath = NormalizeOptionalPath(settings.GameRuntime.ProtonPath);

        if (settings.WindowWidth is not null && !IsValidWindowDimension(settings.WindowWidth.Value))
        {
            settings.WindowWidth = null;
        }

        if (settings.WindowHeight is not null && !IsValidWindowDimension(settings.WindowHeight.Value))
        {
            settings.WindowHeight = null;
        }

        return settings;
    }

    private static bool IsValidWindowDimension(double value) =>
        double.IsFinite(value) && value > 0;

    private static string? NormalizeOptionalPath(string? path)
    {
        path = path?.Trim();
        return string.IsNullOrEmpty(path) ? null : path;
    }

    private const int MinBackgroundVideoVolume = 0;
    private const int MaxBackgroundVideoVolume = 100;

    internal static bool IsValidProxyMode(string value) =>
        value is ProxyModes.Direct or ProxyModes.Auto or ProxyModes.System;

    internal static bool IsValidCloseBehavior(string value) =>
        value is CloseBehaviors.Minimize or CloseBehaviors.Exit;

    internal static bool IsValidAfterLaunchBehavior(string value) =>
        value is AfterLaunchBehaviors.KeepOpen or AfterLaunchBehaviors.Minimize or AfterLaunchBehaviors.Exit;

    internal static bool IsValidLanguage(string value) =>
        value is LauncherLanguages.Auto or LauncherLanguages.English or LauncherLanguages.SimplifiedChinese
            or LauncherLanguages.TraditionalChinese or LauncherLanguages.Japanese;

    internal static bool IsValidThemeMode(string value) =>
        value is ThemeModes.System or ThemeModes.Light or ThemeModes.Dark;

    internal static bool IsValidMotionMode(string value) =>
        value is MotionModes.System or MotionModes.Full or MotionModes.Reduced;

    internal static bool IsValidDownloadSpeedLimit(string value) =>
        value is DownloadSpeedLimits.Unlimited or DownloadSpeedLimits.Speed1MBs or DownloadSpeedLimits.Speed5MBs
            or DownloadSpeedLimits.Speed10MBs or DownloadSpeedLimits.Speed25MBs or DownloadSpeedLimits.Speed50MBs;

    internal static bool IsValidBackgroundFit(string value) =>
        value is BackgroundFits.Fill or BackgroundFits.Uniform or BackgroundFits.UniformToFill;

    internal static bool IsValidBackgroundVideoVolume(int value) =>
        value is >= MinBackgroundVideoVolume and <= MaxBackgroundVideoVolume;

    private delegate string SettingGetter(LauncherSettings settings);
    private delegate void SettingSetter(LauncherSettings settings, string value);

    private static readonly (SettingGetter Get, SettingSetter Set, Func<string, bool> IsValid, string Fallback)[] SettingValidations =
    [
        (s => s.LaunchCheckMode, (s, v) => s.LaunchCheckMode = v,
            v => v is LaunchCheckModes.LocalManifest or LaunchCheckModes.RemoteManifest or LaunchCheckModes.None,
            LaunchCheckModes.LocalManifest),
        (s => s.GameWindowMode, (s, v) => s.GameWindowMode = v,
            v => v is GameWindowModes.Default or GameWindowModes.Fullscreen or GameWindowModes.Maximized or GameWindowModes.Windowed or GameWindowModes.Minimized,
            GameWindowModes.Default),
        (s => s.GameWindowSizeMode, (s, v) => s.GameWindowSizeMode = v,
            v => v is GameWindowSizeModes.Custom or GameWindowSizeModes.FollowLauncher,
            GameWindowSizeModes.Custom),
        (s => s.ProxyMode, (s, v) => s.ProxyMode = v, IsValidProxyMode, ProxyModes.Auto),
        (s => s.CloseBehavior, (s, v) => s.CloseBehavior = v, IsValidCloseBehavior, CloseBehaviors.Minimize),
        (s => s.AfterLaunchBehavior, (s, v) => s.AfterLaunchBehavior = v, IsValidAfterLaunchBehavior, AfterLaunchBehaviors.Minimize),
        (s => s.Language, (s, v) => s.Language = v, IsValidLanguage, LauncherLanguages.Auto),
        (s => s.ThemeMode, (s, v) => s.ThemeMode = v, IsValidThemeMode, ThemeModes.System),
        (s => s.MotionMode, (s, v) => s.MotionMode = v, IsValidMotionMode, MotionModes.System),
        (s => s.StatusDetailMode, (s, v) => s.StatusDetailMode = v,
            v => v is StatusDetailModes.Hidden or StatusDetailModes.Compact,
            StatusDetailModes.Compact),
        (s => s.ThemeColorMode, (s, v) => s.ThemeColorMode = v,
            v => v is ThemeColorModes.Default or ThemeColorModes.System or ThemeColorModes.Wallpaper or ThemeColorModes.Custom,
            ThemeColorModes.Default),
        (s => s.ThemeColorExtractionAlgorithm, (s, v) => s.ThemeColorExtractionAlgorithm = v,
            v => v is ThemeColorExtractionAlgorithms.Octree or ThemeColorExtractionAlgorithms.CelebiScore or ThemeColorExtractionAlgorithms.Wu or ThemeColorExtractionAlgorithms.Wsmeans,
            ThemeColorExtractionAlgorithms.CelebiScore),
        (s => s.ThemeColorVariant, (s, v) => s.ThemeColorVariant = v,
            v => v is ThemeColorVariants.TonalSpot or ThemeColorVariants.Vibrant or ThemeColorVariants.Expressive or ThemeColorVariants.Fidelity or ThemeColorVariants.Content or ThemeColorVariants.Monochrome or ThemeColorVariants.Neutral or ThemeColorVariants.Rainbow,
            ThemeColorVariants.TonalSpot),
        (s => s.NeutralColorStrategy, (s, v) => s.NeutralColorStrategy = v,
            v => v is NeutralColorStrategies.BrandBlue or NeutralColorStrategies.SeedFollowing,
            NeutralColorStrategies.BrandBlue),
        (s => s.DownloadSpeedLimit, (s, v) => s.DownloadSpeedLimit = v, IsValidDownloadSpeedLimit, DownloadSpeedLimits.Unlimited),
        (s => s.PatchUrlGroup, (s, v) => s.PatchUrlGroup = v,
            v => v is PatchUrlGroups.Official or PatchUrlGroups.Cafe,
            PatchUrlGroups.Official),
        (s => s.BackgroundSource, (s, v) => s.BackgroundSource = v,
            v => v is BackgroundSources.Bundled or BackgroundSources.Remote or BackgroundSources.Custom,
            BackgroundSources.Bundled),
        (s => s.BackgroundFit, (s, v) => s.BackgroundFit = v, IsValidBackgroundFit, BackgroundFits.UniformToFill),
        (s => s.UpdateChannel, (s, v) => s.UpdateChannel = v,
            v => v is UpdateChannels.Stable or UpdateChannels.Beta,
            UpdateChannels.Stable),
        (s => s.LogLevel, (s, v) => s.LogLevel = v,
            v => v is LogLevels.Verbose or LogLevels.Debug or LogLevels.Information or LogLevels.Warning or LogLevels.Error or LogLevels.Fatal,
            LogLevels.Information),
        (s => s.ResourcePanelUidSource, (s, v) => s.ResourcePanelUidSource = v,
            v => v is ResourcePanelUidSources.Auto or ResourcePanelUidSources.Custom,
            ResourcePanelUidSources.Auto),
    ];

    private static string NormalizeColor(string? value) =>
        TryNormalizeColor(value) ?? LauncherConstants.DefaultThemeColor;

    private static string? TryNormalizeColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = value.Trim();
        if (text.Length == 7 && text[0] == '#'
            && IsHex(text.AsSpan(1)))
        {
            return $"#FF{text[1..].ToUpperInvariant()}";
        }

        if (text.Length == 9 && text[0] == '#'
            && IsHex(text.AsSpan(1)))
        {
            return $"#{text[1..].ToUpperInvariant()}";
        }

        return null;
    }

    private static bool IsHex(ReadOnlySpan<char> value)
    {
        foreach (var character in value)
        {
            if (!Uri.IsHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    public void Dispose()
    {
        writeLock.Dispose();
    }
}
