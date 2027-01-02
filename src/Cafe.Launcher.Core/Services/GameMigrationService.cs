using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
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

    internal static double CopyProgress(long completed, long bytes) =>
        bytes <= 0 ? 0 : Math.Clamp(completed * 50d / bytes, 0, 100);

    public async Task<IReadOnlyList<string>> MoveAsync(MigrationEstimate plan, LauncherSettings settings, Action<double> progress,
        Func<Task<bool>> canCommit, Func<Task<bool>> isSourceStillSaved, CancellationToken token,
        Func<Task<bool>>? targetActive = null, Action<double>? cleanupProgress = null)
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
        var verified = new List<Verified>();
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
                var stamp = Stamp.Read(input);
                var hash = Crc64Service.InitialValue;
                MigrationFileVersion? version = null;
                using var digest = cleanupProgress == null ? null : IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var from = File.OpenRead(input))
                await using (var to = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created.Add(entry.Relative);
                    if (from.Length != entry.Length) throw new InvalidDataException();
                    if (digest != null) version = MigrationFileVersion.Read(from.SafeFileHandle);
                    int count;
                    while ((count = await from.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
                    {
                        digest?.AppendData(buffer, 0, count);
                        hash = Crc64Service.Update(hash, buffer.AsSpan(0, count));
                        await to.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                        done += count;
                        progress(CopyProgress(done, bytes));
                    }
                }
                var expected = Crc64Service.Finalize(hash);
                if ((entry.Hash != null && expected != entry.Hash) || new FileInfo(output).Length != entry.Length
                    || await crc.ComputeFileAsync(output, cancellationToken: token).ConfigureAwait(false) != expected)
                    throw new InvalidDataException();
                if (digest != null)
                    verified.Add(new(entry.Relative, digest.GetHashAndReset(), stamp, Stamp.Read(output), version));
                done += entry.Length;
                progress(CopyProgress(done, bytes));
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
                var persisted = await writer.UpdateAsync(current =>
                {
                    Validate(source, target, current);
                    current.GamePath = target;
                }, token).ConfigureAwait(false);
                if (!GamePathValidator.PathComparer.Equals(persisted.GamePath, target))
                    throw new IOException();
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

        if (targetActive == null || cleanupProgress == null) return [];
        return await ReleaseAsync(plan, verified, targetActive, cleanupProgress, token).ConfigureAwait(false);
    }

    // The receipt exists only for this invocation. Never rebuild a deletion list
    // by walking the source or reading a possibly changed manifest after commit.
    private readonly record struct Stamp(long Length, DateTime Created, DateTime Written)
    {
        public static Stamp Read(string path)
        {
            var file = new FileInfo(path);
            return new(file.Length, file.CreationTimeUtc, file.LastWriteTimeUtc);
        }
    }

    private sealed record Verified(string Relative, byte[] Digest, Stamp Original, Stamp Copy, MigrationFileVersion? Version);

    private static async Task<bool> DeleteMatchingAsync(MigrationEstimate plan, Verified item,
        byte[] original, byte[] copy, CancellationToken token)
    {
        var source = GamePathValidator.GetSafeFilePath(plan.Source, item.Relative);
        var target = GamePathValidator.GetSafeFilePath(plan.Target, item.Relative);

        bool Matches()
        {
            CheckPath(source);
            CheckPath(target);
            return Stamp.Read(source) == item.Original && Stamp.Read(target) == item.Copy;
        }

        if (!Matches()) return false;
        // Keep the destination open without write/delete sharing through unlink.
        await using var destination = File.OpenRead(target);
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (input.Length != item.Original.Length || destination.Length != input.Length) return false;
        if (MigrationFileVersion.Read(input.SafeFileHandle) != item.Version) return false;
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (long remaining = input.Length; remaining > 0;)
        {
            var length = (int)Math.Min(remaining, original.Length);

            await destination.ReadExactlyAsync(copy.AsMemory(0, length), token).ConfigureAwait(false);
            digest.AppendData(copy, 0, length);
            if (item.Version == null)
            {
                await input.ReadExactlyAsync(original.AsMemory(0, length), token).ConfigureAwait(false);
                if (!original.AsSpan(0, length).SequenceEqual(copy.AsSpan(0, length))) return false;
            }
            remaining -= length;
        }
        if (!digest.GetHashAndReset().AsSpan().SequenceEqual(item.Digest) || !Matches()) return false;
        using var current = File.OpenHandle(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (MigrationFileVersion.Read(current) != item.Version) return false;
        token.ThrowIfCancellationRequested();
        File.Delete(source);
        return true;
    }

    private async Task<IReadOnlyList<string>> ReleaseAsync(MigrationEstimate plan, List<Verified> verified,
        Func<Task<bool>> targetActive, Action<double> report, CancellationToken token)
    {
        var remaining = new List<string>();
        var directories = new HashSet<string>(GamePathValidator.PathComparer);
        var index = 0;
        try
        {
            report(0);
            GamePathValidator.EnsureGameDirectoryName(plan.Source, profile.GameFolderName);
            if (!await targetActive().ConfigureAwait(false))
                return verified.Select(item => item.Relative).ToArray();

            var original = new byte[1024 * 1024];
            var copy = new byte[original.Length];
            while (index < verified.Count)
            {
                token.ThrowIfCancellationRequested();
                var item = verified[index];
                try
                {
                    if (await DeleteMatchingAsync(plan, item, original, copy, token).ConfigureAwait(false))
                    {
                        var path = Path.Combine(plan.Source, item.Relative);
                        for (var parent = Path.GetDirectoryName(path); parent != null && Within(parent, plan.Source); parent = Path.GetDirectoryName(parent))
                            if (!directories.Add(parent)) break;
                    }
                    else remaining.Add(item.Relative);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    remaining.Add(item.Relative);
                }
                index++;
                report(index * 100d / verified.Count);
            }

            // Only remove empty parents of deleted files, up to the validated game root.
            foreach (var directory in directories.OrderByDescending(d => d.Length))
            {
                if (token.IsCancellationRequested) break;
                try
                {
                    CheckPath(directory);
                    Directory.Delete(directory, recursive: false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    // A non-empty directory (including user additions) must survive.
                }
            }
        }
        catch (Exception)
        {
            // The new installation is already active. Cancellation or loss of a
            // safety check stops cleanup without retrying or rolling it back.
            remaining.AddRange(verified.Skip(index).Select(item => item.Relative));
        }
        return remaining;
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
