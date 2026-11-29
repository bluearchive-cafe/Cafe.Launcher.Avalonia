namespace Cafe.Launcher.Core.Services.Update;

/// <summary>
/// Hands a verified, staged package to the detached helper. The caller shuts the
/// launcher down once this returns true; a false result means the update could not
/// be started and the current version stays in place.
/// </summary>
public interface ILauncherUpdateApplier
{
    /// <summary>
    /// Whether this installation ships the detached helper the apply step runs. Only where
    /// this is true does an in-app update path exist at all: without the helper a verified
    /// package could be downloaded but never applied, so the dialog offers the release page
    /// instead of starting a download that is guaranteed to end in a fallback.
    /// </summary>
    bool IsAvailable { get; }

    bool TryStartApply(LauncherSelfUpdatePreparation preparation);

    /// <summary>
    /// Best-effort removal of the Windows helper copies previous updates left under the temp root.
    /// </summary>
    void CleanupAbandonedHelperDirectories();
}
