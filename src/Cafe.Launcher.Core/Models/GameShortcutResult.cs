namespace Cafe.Launcher.Core.Models;

/// <summary>桌面快捷方式创建或移除操作的终态结果。</summary>
public enum GameShortcutStatus
{
    Created,
    UnsupportedPlatform,
    GameNotResolved,
    Failed,

    /// <summary>桌面快捷方式已删除（卸载流程的一部分）。</summary>
    Deleted,

    /// <summary>桌面本来就没有这个快捷方式——不算失败。</summary>
    NotFound
}

/// <summary>桌面快捷方式创建或移除操作的结果，适用时附带失败详情。</summary>
public sealed record GameShortcutResult(GameShortcutStatus Status, string Detail = "");
