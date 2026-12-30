using Cafe.Launcher.Core.Services.Update;

namespace Cafe.Launcher.Testing;

internal sealed class FixedLauncherUpdateHostInfoProvider(LauncherUpdateHostInfo info)
    : ILauncherUpdateHostInfoProvider
{
    public LauncherUpdateHostInfo GetHostInfo() => info;
}
