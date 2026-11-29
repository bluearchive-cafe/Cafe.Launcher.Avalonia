namespace Cafe.Launcher.Updater.Core;

/// <summary>How the downloaded package should be applied.</summary>
public enum UpdateApplyMode
{
    /// <summary>Run the Inno setup executable silently, then relaunch the launcher.</summary>
    Installer,

    /// <summary>Extract the zip over the portable installation directory, then relaunch.</summary>
    Portable,

    /// <summary>Replace the Linux AppImage file in place, then relaunch.</summary>
    AppImage
}
