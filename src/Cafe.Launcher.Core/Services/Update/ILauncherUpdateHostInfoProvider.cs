namespace Cafe.Launcher.Core.Services.Update;

/// <summary>Supplies the current host facts the package selector answers from.</summary>
internal interface ILauncherUpdateHostInfoProvider
{
    LauncherUpdateHostInfo GetHostInfo();
}
