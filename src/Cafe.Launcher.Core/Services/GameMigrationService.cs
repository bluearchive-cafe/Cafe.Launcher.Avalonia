using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services;

public sealed record MigrationEstimate(string Source, string Target, long Bytes, long Available);

public sealed class GameMigrationService(
    YostarGameProfile profile, LauncherDataRoot data, IGameInstallationPath paths,
    ILocalInstallationStateStore installations, DiskSpaceService space, ISavedSettingsWriter writer)
{
    private sealed record Entry(string Relative, long Length, string? Hash);

    private static bool Within(string path, string parent) =>
        path.Equals(parent, GamePathValidator.PathComparison)
        || path.StartsWith(parent + Path.DirectorySeparatorChar, GamePathValidator.PathComparison);

    private static void Separate(string first, string second)
    {
        if (Within(first, second) || Within(second, first))
            throw new InvalidOperationException();
    }

    private static void CheckPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || (!OperatingSystem.IsWindows() && path.Contains('\\')))
            throw new InvalidOperationException();
        var root = Path.GetPathRoot(path)!;
        _ = GamePathValidator.GetSafePath(root, Path.GetRelativePath(root, path));
    }

    private void Validate(string source, string target, LauncherSettings settings)
    {
        var saved = string.IsNullOrWhiteSpace(settings.GamePath)
            ? paths.GetDefaultGamePath() : paths.NormalizeGamePath(settings.GamePath);
        if (!GamePathValidator.PathComparer.Equals(saved, source)
            || paths.NormalizeGamePath(target) != target || File.Exists(data.DownloadStatePath))
            throw new InvalidOperationException();

        Separate(source, target);
        foreach (var path in new[] { source, target })
        {
            CheckPath(path);
            Separate(path, Path.TrimEndingDirectorySeparator(data.Root));
            Separate(path, Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
            if (!string.IsNullOrWhiteSpace(settings.GameRuntime.PrefixPath))
                Separate(path, Path.TrimEndingDirectorySeparator(Path.GetFullPath(settings.GameRuntime.PrefixPath)));
        }
    }

    private async Task<List<Entry>> ReadEntriesAsync(string source, CancellationToken token)
    {
        // Never enumerate the entire installation. Unmanaged files stay with the original.
        var entries = new List<Entry>();
        foreach (var name in new[] { LauncherPaths.GameConfigFileName, LauncherPaths.ManifestFileName })
            entries.Add(new(name, new FileInfo(GamePathValidator.GetSafeFilePath(source, name)).Length, null));

        var state = await installations.ReadAsync(source, token).ConfigureAwait(false);
        if (state.Kind != LocalInstallationStateKind.Valid || state.GameConfig?.Tag != profile.Tag
            || state.Manifest is not { Files.Count: > 0 } manifest || manifest.Name != profile.Tag)
            throw new InvalidDataException();

        foreach (var file in manifest.Files)
        {
            token.ThrowIfCancellationRequested();
            var path = GamePathValidator.GetSafeFilePath(source, file.Path);
            if (!file.TryParseSizeBytes(out var size) || new FileInfo(path).Length != size)
                throw new InvalidDataException();
            entries.Add(new(Path.GetRelativePath(source, path), size, file.Hash));
        }
        // Runtime downloads live outside the launcher manifest. Include only the
        // game's resource trees, never the launcher data root or Wine user profile.
        var known = entries.Select(e => e.Relative).ToHashSet(GamePathValidator.PathComparer);
        var unity = Path.GetFileNameWithoutExtension(profile.GameExecutableFileName) + "_Data";
        foreach (var folder in new[] { "StreamingAssets", Path.Combine(unity, "StreamingAssets") })
        {
            var assets = GamePathValidator.GetSafePath(source, folder);
            if (!Directory.Exists(assets)) continue;
            var pending = new Stack<string>();
            pending.Push(assets);
            while (pending.TryPop(out var directory))
            {
                token.ThrowIfCancellationRequested();
                CheckPath(directory);
                foreach (var child in new DirectoryInfo(directory).EnumerateFileSystemInfos())
                {
                    token.ThrowIfCancellationRequested();
                    if ((child.Attributes & FileAttributes.ReparsePoint) != 0
                        || child.Name.Contains('\\') || child.Name.Contains(':'))
                        throw new InvalidDataException();
                    if (child.Name.Equals("Cookies", StringComparison.OrdinalIgnoreCase)) continue;
                    if (child is DirectoryInfo) pending.Push(child.FullName);
                    else
                    {
                        var relative = Path.GetRelativePath(source, child.FullName);
                        if (known.Add(relative)) entries.Add(new(relative, ((FileInfo)child).Length, null));
                    }
                }
            }
        }
        return entries.OrderBy(e => e.Relative, GamePathValidator.PathComparer).ToList();
    }

    public async Task<MigrationEstimate> EstimateAsync(string source, string target, LauncherSettings settings, CancellationToken token)
    {
        Validate(source, target, settings);
        if (Path.Exists(target)) throw new IOException();
        var entries = await ReadEntriesAsync(source, token).ConfigureAwait(false);
        return new(source, target, entries.Sum(e => e.Length), space.GetAvailableBytes(target) ?? throw new IOException());
    }

    public async Task MoveAsync(MigrationEstimate plan, LauncherSettings settings, Action<double> progress,
        Func<Task<bool>> canCommit, Func<Task<bool>> isSourceStillSaved, CancellationToken token)
    {
        var (source, target, bytes, _) = plan;
        Validate(source, target, settings);
        var entries = await ReadEntriesAsync(source, token).ConfigureAwait(false);
        if (Path.Exists(target) || entries.Sum(e => e.Length) != bytes || !(space.GetAvailableBytes(target) >= bytes))
            throw new IOException();

        var parent = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(parent);
        CheckPath(parent);
        var work = Path.Combine(parent, $".cafe-{Guid.NewGuid():N}");
        if (Path.Exists(work)) throw new IOException();
        Directory.CreateDirectory(work);
        var created = new List<string>();
        var cleanup = true;
        try
        {
            var buffer = new byte[1024 * 1024];
            var crc = new Crc64Service();
            long done = 0;
            foreach (var entry in entries)
            {
                token.ThrowIfCancellationRequested();
                CheckPath(work);
                CheckPath(source);
                var input = GamePathValidator.GetSafeFilePath(source, entry.Relative);
                var output = GamePathValidator.GetSafeFilePath(work, entry.Relative);
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                var hash = Crc64Service.InitialValue;
                await using (var from = File.OpenRead(input))
                await using (var to = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created.Add(entry.Relative);
                    if (from.Length != entry.Length) throw new InvalidDataException();
                    int count;
                    while ((count = await from.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
                    {
                        hash = Crc64Service.Update(hash, buffer.AsSpan(0, count));
                        await to.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                        done += count;
                        progress(done * 50d / bytes);
                    }
                }
                var expected = Crc64Service.Finalize(hash);
                if ((entry.Hash != null && expected != entry.Hash) || new FileInfo(output).Length != entry.Length
                    || await crc.ComputeFileAsync(output, cancellationToken: token).ConfigureAwait(false) != expected)
                    throw new InvalidDataException();
                done += entry.Length;
                progress(done * 50d / bytes);
            }

            if (!(await ReadEntriesAsync(work, token).ConfigureAwait(false)).SequenceEqual(entries)
                || !await canCommit().ConfigureAwait(false))
                throw new InvalidDataException();

            token.ThrowIfCancellationRequested();
            Validate(source, target, settings);
            CheckPath(work);
            Directory.Move(work, target);
            work = target;
            // A settings observer can fail after the durable commit. Never remove a live installation.
            cleanup = false;
            try
            {
                await writer.UpdateAsync(current =>
                {
                    Validate(source, target, current);
                    current.GamePath = target;
                }, token).ConfigureAwait(false);
            }
            catch
            {
                cleanup = await isSourceStillSaved().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            if (cleanup) Cleanup(work, created);
        }
    }

    private static void Cleanup(string work, List<string> created)
    {
        // No recursive delete: foreign entries and interrupted runs are never swept.
        var directories = new HashSet<string>(GamePathValidator.PathComparer) { work };
        foreach (var relative in created)
        {
            CheckPath(work);
            var path = GamePathValidator.GetSafeFilePath(work, relative);
            File.Delete(path);
            for (var parent = Path.GetDirectoryName(path); parent != null && Within(parent, work); parent = Path.GetDirectoryName(parent))
                if (!directories.Add(parent)) break;
        }
        foreach (var directory in directories.OrderByDescending(d => d.Length))
        {
            CheckPath(directory);
            Directory.Delete(directory);
        }
    }
}
