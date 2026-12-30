using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

internal sealed class StubGameRuntime : IGameRuntime
{
    private readonly Func<GameLaunchRequest, GameRuntimeLaunchResult>? launch;

    public StubGameRuntime(IReadOnlyList<GameRuntimeStatusEntry>? entries = null)
    {
        Entries = entries ?? [];
    }

    public StubGameRuntime(Func<GameLaunchRequest, GameRuntimeLaunchResult> launch)
    {
        this.launch = launch;
        Entries = [];
    }

    public IReadOnlyList<GameRuntimeStatusEntry> Entries { get; set; }

    public GameRuntimeConfiguration? LastConfiguration { get; private set; }

    public Func<GameRuntimeConfiguration, CancellationToken, Task<IReadOnlyList<GameRuntimeStatusEntry>>>? Respond { get; set; }

    public Task<GameRuntimeLaunchResult> LaunchAsync(
        GameLaunchRequest request,
        GameRuntimeConfiguration configuration,
        CancellationToken cancellationToken = default) =>
        launch is not null
            ? Task.FromResult(launch(request))
            : throw new NotSupportedException("StubGameRuntime was not configured to launch games.");

    public Task<IReadOnlyList<GameRuntimeStatusEntry>> GetStatusesAsync(
        GameRuntimeConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        LastConfiguration = configuration;
        return Respond?.Invoke(configuration, cancellationToken) ?? Task.FromResult(Entries);
    }
}
