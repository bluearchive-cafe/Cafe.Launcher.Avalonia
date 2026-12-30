using System.Collections.Generic;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Core.Models;

/// <summary>进程检查阻止文件操作的原因；进程名为格式化展示前的实际匹配名称。</summary>
public abstract record GameProcessBlock
{
    private GameProcessBlock() { }

    public sealed record ScanUnavailable : GameProcessBlock;
    public sealed record Running(IReadOnlyList<string> Names) : GameProcessBlock;
}

/// <summary>卸载预检与执行的未本地化结果；仅完成态携带删除统计信息。</summary>
public abstract record GameUninstallResult
{
    private GameUninstallResult() { }

    public bool Success => this is Validated or Completed;

    public sealed record Validated : GameUninstallResult;
    public sealed record Completed(DirectoryDeletionResult Removal, string? KeptPrefixPath) : GameUninstallResult;

    public sealed record Rejected : GameUninstallResult;
    public sealed record PathMissing(string GamePath) : GameUninstallResult;
    public sealed record PathProtected(string GamePath) : GameUninstallResult;
    public sealed record InvalidDirectoryName(string ExpectedName) : GameUninstallResult;
    public sealed record MetadataMissing(string FileName) : GameUninstallResult;
    public sealed record StateReadFailed : GameUninstallResult;
    public sealed record ProcessBlocked(GameProcessBlock Block) : GameUninstallResult;
    public sealed record PathGuardRefused(string GamePath) : GameUninstallResult;
    public sealed record StorageFailed : GameUninstallResult;
}
