namespace Cafe.Launcher.Core.Models;

/// <summary>Phases of an uninstall, including final cleanup after directory deletion.</summary>
public enum UninstallStage
{
    Scanning,
    Deleting,
    Cleanup
}

/// <summary>Entry counts describe the deletion plan, not just files listed in the manifest.</summary>
public readonly record struct UninstallProgress(
    UninstallStage Stage, int Progress, int ProcessedEntryCount = 0, int TotalEntryCount = 0);
