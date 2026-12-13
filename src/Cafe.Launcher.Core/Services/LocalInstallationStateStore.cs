using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// 游戏目录内安装状态（LauncherPaths.GameConfigFileName 与 LauncherPaths.ManifestFileName）的唯一读写入口。
/// 同一路径的所有操作经引用计数信号量串行（见 <c>pathLocks</c>），跨线程安全；
/// 写入先落临时文件再原子替换，进程中断不会留下半写的状态文件。
/// </summary>
internal sealed class LocalInstallationStateStore : ILocalInstallationStateStore
{

    private readonly ConcurrentDictionary<string, PathLockEntry> pathLocks =
        new(GamePathValidator.PathComparer);
    private readonly YostarGameProfile gameProfile;
    private readonly Func<string, CancellationToken, Task>? beforeTempValidation;

    public LocalInstallationStateStore(YostarGameProfile gameProfile)
    {
        this.gameProfile = gameProfile;
    }

    internal LocalInstallationStateStore(
        YostarGameProfile gameProfile,
        Func<string, CancellationToken, Task> beforeTempValidation)
    {
        this.gameProfile = gameProfile;
        this.beforeTempValidation = beforeTempValidation;
    }

    /// <summary>读取安装状态；文件缺失或损坏时返回 <c>NotInstalled</c> 态而非抛错。</summary>
    public async Task<LocalInstallationState> ReadAsync(
        string gamePath,
        CancellationToken cancellationToken = default)
    {
        var normalizedGamePath = NormalizePath(gamePath);
        await using var pathLock = await AcquirePathLockAsync(
            normalizedGamePath,
            cancellationToken).ConfigureAwait(false);
        return await ReadCoreAsync(
            normalizedGamePath,
            Path.Combine(normalizedGamePath, LauncherPaths.GameConfigFileName),
            Path.Combine(normalizedGamePath, LauncherPaths.ManifestFileName),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 校验并提交新的安装状态（临时文件 + 原子替换）。同一 <paramref name="gamePath"/>
    /// 上的并发提交按获取锁顺序串行执行。
    /// </summary>
    public async Task<LocalInstallationState> CommitAsync(
        string gamePath,
        LocalInstallationStateCommit commit,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(commit);
        var normalizedGamePath = NormalizePath(gamePath);
        var copiedCommit = ValidateAndCopyCommit(normalizedGamePath, commit);
        await using var pathLock = await AcquirePathLockAsync(
            normalizedGamePath,
            cancellationToken).ConfigureAwait(false);

        var configPath = Path.Combine(normalizedGamePath, LauncherPaths.GameConfigFileName);
        var manifestPath = Path.Combine(normalizedGamePath, LauncherPaths.ManifestFileName);
        var tempConfigPath = $"{configPath}.tmp";
        var tempManifestPath = $"{manifestPath}.tmp";

        try
        {
            if (!Directory.Exists(normalizedGamePath))
            {
                throw new DirectoryNotFoundException(
                    $"Game installation directory does not exist: {normalizedGamePath}");
            }

            var manifestFiles = copiedCommit.Files
                .Select(file =>
                {
                    var manifestFile = new ManifestFile
                    {
                        Path = file.Path,
                        Size = file.Size.ToString(CultureInfo.InvariantCulture),
                        Hash = file.Crc64
                    };
                    manifestFile.Vc = OfficialHashService.GetManifestFileHash(manifestFile);
                    return manifestFile;
                })
                .ToList();
            var manifest = new LocalManifest
            {
                Name = gameProfile.Tag,
                Version = copiedCommit.Version,
                Basis = copiedCommit.ManifestBasis,
                Files = manifestFiles
            };
            manifest.Vc = OfficialHashService.GetManifestInfoHash(
                manifest.Name,
                manifest.Version,
                manifest.Basis);
            var config = new GameLauncherConfig
            {
                Tag = gameProfile.Tag,
                Name = copiedCommit.ExecutableName,
                Params = copiedCommit.LaunchParameters.ToArray(),
                Version = copiedCommit.Version
            };
            config.Vc = OfficialHashService.GetGameConfigHash(config);

            await File.WriteAllTextAsync(
                tempManifestPath,
                JsonSerializer.Serialize(manifest, CoreStorageJsonContext.Default.LocalManifest),
                cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(
                tempConfigPath,
                JsonSerializer.Serialize(config, CoreStorageJsonContext.Default.GameLauncherConfig),
                cancellationToken).ConfigureAwait(false);

            if (beforeTempValidation is not null)
            {
                await beforeTempValidation(normalizedGamePath, cancellationToken).ConfigureAwait(false);
            }

            var tempState = await ReadCoreAsync(
                normalizedGamePath,
                tempConfigPath,
                tempManifestPath,
                cancellationToken).ConfigureAwait(false);
            if (tempState.Kind != LocalInstallationStateKind.Valid)
            {
                return tempState;
            }

            ClearReadOnlyIfPresent(manifestPath);
            ClearReadOnlyIfPresent(configPath);
            File.Move(tempManifestPath, manifestPath, overwrite: true);
            File.Move(tempConfigPath, configPath, overwrite: true);
            // tempState 已通过完整 JSON 架构、版本号与全量 MD5 Vc 校验，原子替换成功后直接
            // 构造最终状态，避免立刻二次全量读盘反序列化与重算整份清单 MD5。
            return new LocalInstallationState
            {
                Kind = LocalInstallationStateKind.Valid,
                GamePath = normalizedGamePath,
                ConfigPath = configPath,
                ManifestPath = manifestPath,
                GameConfig = tempState.GameConfig,
                Manifest = tempState.Manifest
            };
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
            return CreateFailure(
                LocalInstallationStateKind.IoFailure,
                normalizedGamePath,
                configPath,
                manifestPath,
                exception.Message);
        }
        finally
        {
            FileCleanup.TryDelete(tempManifestPath);
            FileCleanup.TryDelete(tempConfigPath);
        }
    }

    /// <summary>删除安装状态文件并返回卸载前的最终状态快照。</summary>
    public async Task<LocalInstallationState> DeleteAsync(
        string gamePath,
        CancellationToken cancellationToken = default)
    {
        var normalizedGamePath = NormalizePath(gamePath);
        await using var pathLock = await AcquirePathLockAsync(
            normalizedGamePath,
            cancellationToken).ConfigureAwait(false);
        var configPath = Path.Combine(normalizedGamePath, LauncherPaths.GameConfigFileName);
        var manifestPath = Path.Combine(normalizedGamePath, LauncherPaths.ManifestFileName);

        try
        {
            ClearReadOnlyIfPresent(manifestPath);
            ClearReadOnlyIfPresent(configPath);
            File.Delete(manifestPath);
            File.Delete(configPath);
            return CreateFailure(
                LocalInstallationStateKind.NotInstalled,
                normalizedGamePath,
                configPath,
                manifestPath,
                null);
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
            return CreateFailure(
                LocalInstallationStateKind.IoFailure,
                normalizedGamePath,
                configPath,
                manifestPath,
                exception.Message);
        }
    }

    private async Task<LocalInstallationState> ReadCoreAsync(
        string gamePath,
        string configPath,
        string manifestPath,
        CancellationToken cancellationToken)
    {
        // 六个失败出口只差 kind 与错误文本，路径三件套是本方法的局部变量。
        LocalInstallationState Failure(LocalInstallationStateKind kind, string? error = null) =>
            CreateFailure(kind, gamePath, configPath, manifestPath, error);

        try
        {
            var configExists = File.Exists(configPath);
            var manifestExists = File.Exists(manifestPath);
            if (!configExists && !manifestExists)
            {
                return Failure(LocalInstallationStateKind.NotInstalled);
            }

            if (!configExists || !manifestExists)
            {
                return Failure(LocalInstallationStateKind.Corrupted);
            }

            var config = await ReadConfigAsync(configPath, cancellationToken).ConfigureAwait(false);
            var manifest = await ReadManifestAsync(manifestPath, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(config.Version, manifest.Version, StringComparison.Ordinal))
            {
                return Failure(LocalInstallationStateKind.Corrupted);
            }

            return new LocalInstallationState
            {
                Kind = LocalInstallationStateKind.Valid,
                GamePath = gamePath,
                ConfigPath = configPath,
                ManifestPath = manifestPath,
                GameConfig = config,
                Manifest = manifest
            };
        }
        catch (JsonException)
        {
            return Failure(LocalInstallationStateKind.Corrupted);
        }
        catch (InvalidDataException)
        {
            return Failure(LocalInstallationStateKind.Corrupted);
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
            return Failure(LocalInstallationStateKind.IoFailure, exception.Message);
        }
    }

    private static async Task<GameLauncherConfig> ReadConfigAsync(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = RequireObject(document.RootElement);
        RequireNonEmptyString(root, "tag");
        RequireNonEmptyString(root, "name");
        RequireNonEmptyString(root, "version");
        RequireNonEmptyString(root, "vc");
        var parameters = RequireProperty(root, "params");
        if (parameters.ValueKind != JsonValueKind.Array
            || parameters.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String))
        {
            throw new InvalidDataException("Invalid params.");
        }

        var config = document.RootElement.Deserialize(CoreStorageJsonContext.Default.GameLauncherConfig)
            ?? throw new InvalidDataException("Invalid game launcher config.");
        if (!OfficialHashService.IsGameConfigHashValid(config))
        {
            throw new InvalidDataException("Invalid game launcher config Vc.");
        }

        return config;
    }

    private static async Task<LocalManifest> ReadManifestAsync(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = RequireObject(document.RootElement);
        RequireNonEmptyString(root, "name");
        RequireNonEmptyString(root, "version");
        RequireNonEmptyString(root, "basis");
        RequireNonEmptyString(root, "vc");
        var files = RequireProperty(root, "files");
        if (files.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Invalid files.");
        }

        foreach (var item in files.EnumerateArray())
        {
            var file = RequireObject(item);
            RequireNonEmptyString(file, "path");
            var size = RequireNonEmptyString(file, "size");
            var hash = RequireNonEmptyString(file, "hash");
            RequireNonEmptyString(file, "vc");
            if (!long.TryParse(
                    size,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var parsedSize)
                || parsedSize < 0
                || !ulong.TryParse(
                    hash,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out _))
            {
                throw new InvalidDataException("Invalid manifest file numeric value.");
            }
        }

        var manifest = document.RootElement.Deserialize(CoreStorageJsonContext.Default.LocalManifest)
            ?? throw new InvalidDataException("Invalid manifest.");
        if (!OfficialHashService.IsManifestInfoHashValid(manifest)
            || manifest.Files.Any(file => !OfficialHashService.IsManifestFileHashValid(file)))
        {
            throw new InvalidDataException("Invalid manifest Vc.");
        }

        return manifest;
    }

    private static JsonElement RequireObject(JsonElement value)
    {
        return value.ValueKind == JsonValueKind.Object
            ? value
            : throw new InvalidDataException("Expected JSON object.");
    }

    private static JsonElement RequireProperty(JsonElement value, string propertyName)
    {
        return value.TryGetProperty(propertyName, out var property)
            ? property
            : throw new InvalidDataException($"Missing property: {propertyName}");
    }

    private static string RequireNonEmptyString(JsonElement value, string propertyName)
    {
        var property = RequireProperty(value, propertyName);
        if (property.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException($"Invalid property: {propertyName}");
        }

        var text = property.GetString();
        return !string.IsNullOrWhiteSpace(text)
            ? text
            : throw new InvalidDataException($"Empty property: {propertyName}");
    }

    private static LocalInstallationStateCommit ValidateAndCopyCommit(
        string gamePath,
        LocalInstallationStateCommit commit)
    {
        if (string.IsNullOrWhiteSpace(commit.Version))
        {
            throw new ArgumentException("Version is required.", nameof(commit));
        }

        if (string.IsNullOrWhiteSpace(commit.ManifestBasis))
        {
            throw new ArgumentException("Manifest basis is required.", nameof(commit));
        }

        if (string.IsNullOrWhiteSpace(commit.ExecutableName))
        {
            throw new ArgumentException("Executable name is required.", nameof(commit));
        }

        ArgumentNullException.ThrowIfNull(commit.LaunchParameters);
        ArgumentNullException.ThrowIfNull(commit.Files);
        var launchParameters = commit.LaunchParameters.ToArray();
        if (launchParameters.Any(parameter => parameter is null))
        {
            throw new ArgumentException("Launch parameters cannot contain null.", nameof(commit));
        }

        var files = commit.Files.ToArray();
        var paths = new HashSet<string>(GamePathValidator.PathComparer);
        foreach (var file in files)
        {
            ArgumentNullException.ThrowIfNull(file);
            if (string.IsNullOrWhiteSpace(file.Path))
            {
                throw new ArgumentException("File path is required.", nameof(commit));
            }

            if (file.Size < 0)
            {
                throw new ArgumentException("File size cannot be negative.", nameof(commit));
            }

            if (string.IsNullOrEmpty(file.Crc64)
                || !ulong.TryParse(
                    file.Crc64,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out _))
            {
                throw new ArgumentException(
                    "File CRC64 must be an unsigned decimal string.",
                    nameof(commit));
            }

            string fullPath;
            try
            {
                fullPath = GamePathValidator.GetSafePath(gamePath, file.Path);
            }
            catch (InvalidOperationException exception)
            {
                throw new ArgumentException("File path escapes the game directory.", nameof(commit), exception);
            }

            if (string.Equals(fullPath, gamePath, GamePathValidator.PathComparison)
                || !paths.Add(fullPath))
            {
                throw new ArgumentException("File paths must be unique files.", nameof(commit));
            }
        }

        return new LocalInstallationStateCommit(
            commit.Version,
            commit.ManifestBasis,
            commit.ExecutableName,
            launchParameters,
            files);
    }

    private async Task<PathLockReleaser> AcquirePathLockAsync(
        string gamePath,
        CancellationToken cancellationToken)
    {
        PathLockEntry entry;
        while (true)
        {
            entry = pathLocks.GetOrAdd(gamePath, static _ => new PathLockEntry());
            lock (entry)
            {
                if (entry.Removed)
                {
                    continue;
                }

                entry.ReferenceCount++;
                break;
            }
        }

        try
        {
            await entry.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new PathLockReleaser(this, gamePath, entry);
        }
        catch
        {
            ReleaseReference(gamePath, entry, releaseSemaphore: false);
            throw;
        }
    }

    private void ReleaseReference(
        string gamePath,
        PathLockEntry entry,
        bool releaseSemaphore)
    {
        if (releaseSemaphore)
        {
            entry.Semaphore.Release();
        }

        lock (entry)
        {
            entry.ReferenceCount--;
            if (entry.ReferenceCount == 0)
            {
                entry.Removed = true;
                pathLocks.TryRemove(
                    new KeyValuePair<string, PathLockEntry>(gamePath, entry));
                entry.Semaphore.Dispose();
            }
        }
    }

    private static LocalInstallationState CreateFailure(
        LocalInstallationStateKind kind,
        string gamePath,
        string configPath,
        string manifestPath,
        string? error)
    {
        return new LocalInstallationState
        {
            Kind = kind,
            GamePath = gamePath,
            ConfigPath = configPath,
            ManifestPath = manifestPath,
            Error = error
        };
    }

    private static string NormalizePath(string path)
    {
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private sealed class PathLockEntry
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);

        public int ReferenceCount { get; set; }

        public bool Removed { get; set; }
    }

    private readonly struct PathLockReleaser : IAsyncDisposable
    {
        private readonly LocalInstallationStateStore owner;
        private readonly string gamePath;
        private readonly PathLockEntry entry;

        public PathLockReleaser(
            LocalInstallationStateStore owner,
            string gamePath,
            PathLockEntry entry)
        {
            this.owner = owner;
            this.gamePath = gamePath;
            this.entry = entry;
        }

        public ValueTask DisposeAsync()
        {
            owner.ReleaseReference(gamePath, entry, releaseSemaphore: true);
            return ValueTask.CompletedTask;
        }
    }

    private static void ClearReadOnlyIfPresent(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReadOnly) != 0)
        {
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        }
    }
}
