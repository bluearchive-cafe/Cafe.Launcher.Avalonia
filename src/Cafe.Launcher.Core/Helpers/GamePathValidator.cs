using System;
using System.IO;

namespace Cafe.Launcher.Core.Helpers;

/// <summary>
/// 供下载与卸载等流程共用的路径安全校验工具，确保拼装出的文件路径不会逃逸出游戏根目录（防范路径穿越）。
/// </summary>
public static class GamePathValidator
{
    /// <summary>与路径比较规则一致的集合比较器，用于删除计划的路径去重。</summary>
    public static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// 按平台区分的文件系统路径比较方式：供游戏目录逃逸检查、前缀元数据与设置路径比对共用。
    /// </summary>
    /// <remarks>
    /// Windows 文件系统通常不区分大小写，而 Linux 区分大小写；若在 Linux 上忽略大小写，
    /// 大小写不同的路径可能绕过根目录逃逸校验。
    /// </remarks>
    public static StringComparison PathComparison =>
        OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    /// <summary>
    /// 基于游戏根目录解析相对文件路径；若结果路径逃逸出根目录或包含 reparse point，则抛出
    /// <see cref="InvalidOperationException"/>。
    /// </summary>
    public static string GetSafePath(string gameRoot, string relativePath)
    {
        var root = Path.GetFullPath(gameRoot);

        // 去除前导目录分隔符：Path.Combine 会将带前导分隔符的路径视为绝对根路径。
        var sanitized = relativePath.Replace('/', Path.DirectorySeparatorChar)
                                     .Replace('\\', Path.DirectorySeparatorChar)
                                     .TrimStart(Path.DirectorySeparatorChar, '/', '\\');

        var target = Path.GetFullPath(Path.Combine(root, sanitized));

        // 将根目录规范化为带单个尾部分隔符的形式。
        // 若不先 TrimEnd，像 "C:\" 这样的盘根追加分隔符后会变成 "C:\\"，
        // 无法与 Path.GetFullPath 返回的 "C:\data\file.bin"（单个反斜杠）匹配。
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
    /// 校验游戏目录末级名称是否符合预期，否则抛出 <see cref="InvalidOperationException"/>；
    /// 供下载计划与卸载预检共同守卫同一末级目录名约定。
    /// </summary>
    /// <param name="gamePath">待校验的游戏根目录路径。</param>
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
    /// 解析必须指向游戏根目录内某个文件的相对路径，拒绝规范化后等价于根目录自身的输入（如空路径、"."、"sub/.."）。
    /// 下载、安装与差异比对都需要具体文件目标：若允许解析到根目录，拼接临时文件后缀时可能生成
    /// 位于游戏目录之外的同级文件 <c>&lt;gameRoot&gt;.tmp</c>。
    /// </summary>
    public static string GetSafeFilePath(string gameRoot, string relativePath)
    {
        var target = GetSafePath(gameRoot, relativePath);
        // "." 和 "sub/.." 规范化后仍可能保留尾部分隔符；去除后再比较，确保所有指向根目录的形式都被拒绝。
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
