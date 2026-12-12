namespace Cafe.Launcher.Core.Models;

/// <summary>Terminal outcome of a desktop shortcut creation or removal attempt.</summary>
public enum GameShortcutStatus
{
    Created,
    UnsupportedPlatform,
    GameNotResolved,
    Failed,

    /// <summary>桌面快捷方式已删除（卸载的一部分，ADR-030）。</summary>
    Deleted,

    /// <summary>桌面本来就没有这个快捷方式——不算失败。</summary>
    NotFound
}

/// <summary>Result of a desktop shortcut creation or removal attempt, with failure detail when applicable.</summary>
public sealed record GameShortcutResult(GameShortcutStatus Status, string Detail = "");
