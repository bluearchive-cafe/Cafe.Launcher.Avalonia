using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Core.Services.GameDownload;

/// <summary>
/// Persists the local installation state (manifest and game launcher config) after
/// verification succeeds, and checks whether the existing on-disk state already
/// matches the target commit so read-only zero-diff checks can skip rewriting.
/// </summary>
internal sealed class InstallationStateCommitter
{
    private readonly ILocalInstallationStateStore localInstallationStateStore;

    /// <summary>Initializes the committer over the local installation state store.</summary>
    public InstallationStateCommitter(ILocalInstallationStateStore localInstallationStateStore)
    {
        this.localInstallationStateStore = localInstallationStateStore;
    }

    /// <summary>Commits the resolved game configuration and verified file manifest to disk.</summary>
    public async Task CommitAsync(
        string gamePath,
        GameConfigResponse gameConfig,
        IReadOnlyList<ManifestFile> files,
        CancellationToken cancellationToken)
    {
        var commit = new LocalInstallationStateCommit(
            gameConfig.GameLatestVersion ?? "",
            gameConfig.GameLatestFilePath ?? "",
            gameConfig.GameStartExeName ?? "",
            gameConfig.GameStartParams ?? [],
            files.Select(file => new LocalInstallationFile(
                file.Path,
                file.SizeBytes,
                file.Hash)).ToArray());
        var state = await localInstallationStateStore.CommitAsync(
            gamePath,
            commit,
            cancellationToken).ConfigureAwait(false);
        if (state.Kind != LocalInstallationStateKind.Valid)
        {
            throw new IOException(state.Error ?? $"Local installation state commit failed: {state.Kind}.");
        }
    }

    /// <summary>
    /// 判断现有本地安装状态是否已与将要提交的内容完全一致（版本、manifest basis、
    /// 启动配置与全部文件清单）。一致时提交是纯粹的重写，可安全跳过。
    /// </summary>
    public static bool MatchesCommit(
        string gameTag,
        LocalInstallationState localGame,
        GameConfigResponse gameConfig,
        IReadOnlyList<ManifestFile> files)
    {
        if (localGame.Kind != LocalInstallationStateKind.Valid
            || localGame.Manifest is null
            || localGame.GameConfig is null)
        {
            return false;
        }

        var manifest = localGame.Manifest;
        var config = localGame.GameConfig;
        var latestVersion = gameConfig.GameLatestVersion ?? "";
        if (!string.Equals(manifest.Name, gameTag, StringComparison.Ordinal)
            || !string.Equals(manifest.Version, latestVersion, StringComparison.Ordinal)
            || !string.Equals(manifest.Basis, gameConfig.GameLatestFilePath ?? "", StringComparison.Ordinal)
            || !string.Equals(config.Tag, gameTag, StringComparison.Ordinal)
            || !string.Equals(config.Version, latestVersion, StringComparison.Ordinal)
            || !string.Equals(config.Name, gameConfig.GameStartExeName ?? "", StringComparison.Ordinal))
        {
            return false;
        }

        if (!config.Params.SequenceEqual(gameConfig.GameStartParams ?? [], StringComparer.Ordinal))
        {
            return false;
        }

        if (manifest.Files.Count != files.Count)
        {
            return false;
        }

        var existingByPath = new Dictionary<string, ManifestFile>(manifest.Files.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var existing in manifest.Files)
        {
            if (!existingByPath.TryAdd(existing.Path, existing))
            {
                return false;
            }
        }

        foreach (var file in files)
        {
            if (!existingByPath.TryGetValue(file.Path, out var existing)
                || !string.Equals(existing.Hash, file.Hash, StringComparison.Ordinal)
                || !string.Equals(
                    existing.Size,
                    file.SizeBytes.ToString(CultureInfo.InvariantCulture),
                    StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
