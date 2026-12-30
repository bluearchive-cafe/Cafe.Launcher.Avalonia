using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

public sealed class GameWindowStateServiceTests
{
    private static readonly RunningGameQuery Query = new(["BlueArchive"]);

    [Theory]
    [InlineData(GameWindowModes.Fullscreen)]
    [InlineData(GameWindowModes.Windowed)]
    public async Task ApplyAsync_WithNonPostLaunchMode_DoesNotFindOrChangeWindow(string mode)
    {
        var backend = new FakeBackend();
        var service = Create(backend);

        await service.ApplyAsync(mode, Query);

        Assert.Equal(0, backend.FindCalls);
        Assert.Empty(backend.Actions);
    }

    [Fact]
    public async Task ApplyAsync_WhenPlatformIsNotWindows_IsNoOp()
    {
        var backend = new FakeBackend { Windows = [42] };
        var service = new GameWindowStateService(backend, (_, _) => Task.CompletedTask, () => false);

        await service.ApplyAsync(GameWindowModes.Maximized, Query);

        Assert.Equal(0, backend.FindCalls);
        Assert.Empty(backend.Actions);
    }

    [Theory]
    [InlineData(GameWindowModes.Maximized, "maximize")]
    [InlineData(GameWindowModes.Minimized, "minimize")]
    public async Task ApplyAsync_WhenWindowAppearsAfterPolling_AppliesRequestedStateOnce(string mode, string expected)
    {
        var backend = new FakeBackend { Windows = [0, 0, 42] };
        var delays = 0;
        var service = new GameWindowStateService(backend, (_, _) =>
        {
            delays++;
            return Task.CompletedTask;
        }, () => true);

        await service.ApplyAsync(mode, Query);

        Assert.Equal(4, backend.FindCalls);
        Assert.Equal(3, delays);
        Assert.Equal([expected + ":42"], backend.Actions);
    }

    [Fact]
    public async Task ApplyAsync_WhenWindowNeverAppears_StopsAfterWaitBudget()
    {
        var backend = new FakeBackend();
        var delays = 0;
        var service = new GameWindowStateService(backend, (_, _) =>
        {
            delays++;
            return Task.CompletedTask;
        }, () => true);
        var expectedAttempts = (int)Math.Ceiling(
            GameWindowStateService.WaitTimeout.TotalMilliseconds / GameWindowStateService.PollInterval.TotalMilliseconds);

        await service.ApplyAsync(GameWindowModes.Maximized, Query);

        Assert.Equal(expectedAttempts, backend.FindCalls);
        Assert.Equal(expectedAttempts - 1, delays);
        Assert.Empty(backend.Actions);
    }

    [Fact]
    public async Task ApplyAsync_WhenNoKnownNames_IsNoOp()
    {
        var backend = new FakeBackend { Windows = [42] };
        var service = Create(backend);

        await service.ApplyAsync(GameWindowModes.Maximized, new RunningGameQuery([]));

        Assert.Equal(0, backend.FindCalls);
        Assert.Empty(backend.Actions);
    }

    [Fact]
    public async Task ApplyAsync_WhenCancelled_PropagatesCancellationWithoutAction()
    {
        using var cts = new CancellationTokenSource();
        var backend = new FakeBackend();
        var service = new GameWindowStateService(backend, (_, token) =>
        {
            cts.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }, () => true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.ApplyAsync(GameWindowModes.Minimized, Query, cts.Token));
        Assert.Empty(backend.Actions);
    }

    [Fact]
    public void WindowsBackend_WithEmptyQuery_ReturnsNoWindow()
    {
        var backend = new WindowsGameWindowStateBackend();

        Assert.Equal(0, backend.FindGameWindow(new RunningGameQuery([])));
    }

    private static GameWindowStateService Create(FakeBackend backend) =>
        new(backend, (_, _) => Task.CompletedTask, () => true);

    private sealed class FakeBackend : IGameWindowStateBackend
    {
        private int next;

        public nint[] Windows { get; init; } = [];
        public int FindCalls { get; private set; }
        public List<string> Actions { get; } = [];

        public nint FindGameWindow(RunningGameQuery query)
        {
            FindCalls++;
            return next < Windows.Length ? Windows[next++] : 0;
        }

        public void Maximize(nint window)
        {
            Actions.Add("maximize:" + window);
            maximized = true;
            minimized = false;
        }

        public void Minimize(nint window)
        {
            Actions.Add("minimize:" + window);
            minimized = true;
            maximized = false;
        }

        public bool IsMaximized(nint window) => maximized;

        public bool IsMinimized(nint window) => minimized;

        public string DescribeWindow(nint window) => "fake-window";

        private bool maximized;
        private bool minimized;
    }
}
