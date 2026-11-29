namespace Cafe.Launcher.Core.Services.Update;

/// <summary>
/// Hands a verified, staged package to a detached helper or package-manager terminal. The caller shuts the
/// launcher down once this returns true; a false result means the update could not
/// be started and the current version stays in place.
/// </summary>
public interface ILauncherUpdateApplier
{
    /// <summary>
    /// Whether the tools needed to apply a verified package are available for this installation.
    /// </summary>
    bool IsAvailable { get; }

    bool TryStartApply(LauncherSelfUpdatePreparation preparation);

    /// <summary>
    /// Best-effort removal of the Windows helper copies previous updates left under the temp root.
    /// </summary>
    void CleanupAbandonedHelperDirectories();
}
