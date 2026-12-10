using System;
using System.IO;

namespace Cafe.Launcher.Core.Helpers;

/// <summary>
/// Shared path-safety validation used by GameDownloadService and GameUninstallService.
/// Ensures constructed file paths never escape the root game directory (path-traversal prevention).
/// </summary>
public static class GamePathValidator
{
    /// <summary>与路径比较规则一致的集合比较器，用于删除计划的路径去重。</summary>
    public static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    // Windows filesystems are typically case-insensitive; Linux/macOS are
    // case-sensitive, so a case-insensitive root check there would let a
    // differently-cased path bypass the escape validation.
    /// <summary>
    /// Platform-aware path comparison for filesystem paths: the single definition shared
    /// by game-tree escape checks, prefix metadata and settings path comparisons.
    /// </summary>
    public static StringComparison PathComparison =>
        OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    /// <summary>
    /// Resolves a relative file path against the game root directory, throwing
    /// <see cref="InvalidOperationException"/> if the resulting path escapes the root.
    /// </summary>
    public static string GetSafePath(string gameRoot, string relativePath)
    {
        var root = Path.GetFullPath(gameRoot);

        // Strip leading directory separators — Path.Combine treats them as rooted paths
        var sanitized = relativePath.Replace('/', Path.DirectorySeparatorChar)
                                     .Replace('\\', Path.DirectorySeparatorChar)
                                     .TrimStart(Path.DirectorySeparatorChar, '/', '\\');

        var target = Path.GetFullPath(Path.Combine(root, sanitized));

        // Normalize root to a single trailing separator.
        // Without TrimEnd, a drive-root path like "C:\" produces "C:\\" after appending
        // Path.DirectorySeparatorChar, which won't match Path.GetFullPath output like
        // "C:\data\file.bin" (single backslash).
        var rootWithSep = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        if (!target.StartsWith(rootWithSep, PathComparison)
            && !string.Equals(target, root, PathComparison))
        {
            throw new InvalidOperationException($"Path escapes game directory: {relativePath}");
        }

        EnsureExistingPathComponentsAreNotReparsePoints(root, target, relativePath);
        return target;
    }

    /// <summary>
    /// Validates that the game directory has the expected folder name, throwing
    /// <see cref="InvalidOperationException"/> otherwise. Moved here from
    /// <c>DownloadSession</c> (D5): both the download plan and the uninstall
    /// precheck guard the same leaf-name contract.
    /// </summary>
    /// <param name="expectedFolderName">
    /// 期望的目录名，由调用方从 <see cref="Models.YostarGameProfile.GameFolderName"/> 取。
    /// 做成参数而不是读常量：「这是哪款游戏的目录」属于档案，不属于路径校验。
    /// </param>
    public static void EnsureGameDirectoryName(string gamePath, string expectedFolderName)
    {
        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gamePath));
        if (!string.Equals(Path.GetFileName(fullPath), expectedFolderName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Game directory name must be {expectedFolderName}.");
        }
    }

    /// <summary>
    /// Resolves a relative path that must name a file inside the game root, rejecting entries
    /// that canonicalize to the root itself (empty path, ".", "sub/.."). Download, install and
    /// diff callers need a file target: a root-canonicalizing entry would otherwise produce the
    /// sibling temp file "&lt;gameRoot&gt;.tmp", i.e. a write outside the game directory.
    /// </summary>
    public static string GetSafeFilePath(string gameRoot, string relativePath)
    {
        var target = GetSafePath(gameRoot, relativePath);
        // "." and "sub/.." keep a trailing separator through canonicalization; compare
        // without it so every root-canonicalizing form is rejected.
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameRoot));
        if (string.Equals(Path.TrimEndingDirectorySeparator(target), root, PathComparison))
        {
            throw new InvalidOperationException(
                $"Path does not name a file inside the game directory: {relativePath}");
        }

        return target;
    }

    private static void EnsureExistingPathComponentsAreNotReparsePoints(
        string root,
        string target,
        string relativePath)
    {
        if (!ThrowIfReparsePoint(Path.TrimEndingDirectorySeparator(root), relativePath))
        {
            return;
        }

        var relativeTarget = Path.GetRelativePath(root, target);
        if (relativeTarget == ".")
        {
            return;
        }

        var current = root;
        foreach (var segment in relativeTarget.Split(
                     [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            if (!ThrowIfReparsePoint(current, relativePath))
            {
                break;
            }
        }
    }

    private static bool ThrowIfReparsePoint(string path, string relativePath)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }

        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException(
                $"Path contains a reparse point and is not safe for game file operations: {relativePath}");
        }

        return true;
    }
}
