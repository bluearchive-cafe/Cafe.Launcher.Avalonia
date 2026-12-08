using System;

namespace Cafe.Launcher.UI.Services;

/// <summary>Shell-owned actions and availability for the native tray. Call actions on the UI thread.</summary>
internal interface ISystemTrayActions
{
    /// <summary>Raised when menu availability, product title, or game session presentation changes; may run off the UI thread.</summary>
    event Action? Changed;

    /// <summary>Current display product name mirrored by the tray tooltip and title item.</summary>
    string ProductName { get; }

    /// <summary>Whether the existing launch flow can be entered from the tray.</summary>
    bool CanStartGame { get; }

    /// <summary>Whether an active game session can be requested to terminate from the tray.</summary>
    bool CanTerminateGame { get; }

    /// <summary>Whether the launcher is waiting for the game's process family.</summary>
    bool IsGameStarting { get; }

    /// <summary>Whether the monitored game session is running.</summary>
    bool IsGameRunning { get; }

    /// <summary>Whether settings can be opened without bypassing a modal surface.</summary>
    bool CanOpenSettings { get; }

    /// <summary>Normal exit is unavailable while uninstall owns the filesystem.</summary>
    bool CanExit { get; }

    /// <summary>Rechecks availability and invokes the existing game launch command.</summary>
    void StartGame();

    /// <summary>Rechecks availability and requests confirmation to terminate the running game.</summary>
    void TerminateGame();

    /// <summary>Opens settings without toggling an already visible editor or discarding its draft.</summary>
    void OpenSettings();
}
