using Cafe.Launcher.UI.Helpers;

namespace Cafe.Launcher.Tests;

public sealed class SnackbarHostViewModelTests : IDisposable
{
    private readonly SnackbarService service = new();
    private readonly SnackbarHostViewModel host;
    private readonly List<(TimeSpan Duration, CancellationToken Token, TaskCompletionSource Gate)> timers = [];

    public SnackbarHostViewModelTests()
    {
        host = new(service, new RecordingDiagnostics(), action => { action(); return Task.CompletedTask; },
            (duration, token) =>
            {
                var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                timers.Add((duration, token, gate));
                return gate.Task.WaitAsync(token);
            });
    }

    [Fact]
    public void PlainMessages_CoalesceVisibleAndQueuedDuplicates_AndRestartFullDuration()
    {
        service.Show("First", MessageSeverity.Error);
        service.Show("First", MessageSeverity.Error);
        service.Show("Second");
        service.Show("Second");
        var first = Assert.Single(host.ActiveSnackbars);
        Assert.Equal(TimeSpan.FromSeconds(4), Assert.Single(timers).Duration);
        host.SetInteraction(first, true);
        Assert.True(timers[0].Token.IsCancellationRequested);
        host.SetInteraction(first, false);
        Assert.Equal(TimeSpan.FromSeconds(4), timers[1].Duration);
        host.Dismiss(first);
        var second = Assert.Single(host.ActiveSnackbars);
        Assert.Equal("Second", second.Message);
        host.Dismiss(first);
        Assert.Same(second, host.Current);
        host.Dismiss(second);
        Assert.Empty(host.ActiveSnackbars);
    }

    [Fact]
    public void LongText_UsesTenSeconds_AndActionsRemainUntilIndividuallyConsumed()
    {
        service.Show(new string('a', 90), MessageSeverity.Success);
        var calls = new List<int>();
        for (var i = 1; i <= 2; i++)
        {
            var number = i;
            service.Show("Same", action: new("Open", () => calls.Add(number)));
        }
        host.Dismiss(host.Current!);
        var first = host.Current!;
        host.ExecuteActionCommand.Execute(first);
        host.ExecuteActionCommand.Execute(first);
        host.ExecuteActionCommand.Execute(host.Current);
        Assert.Equal([1, 2], calls);
        Assert.Null(host.Current);
        Assert.Equal(TimeSpan.FromSeconds(10), Assert.Single(timers).Duration);
    }

    [Fact]
    public void ReplacementAndWithdrawal_CoverBothVisibleAndPendingItems()
    {
        service.Show("old", key: "save");
        service.Show("hidden", action: new("View", () => Assert.Fail()), key: "task");
        service.Show("tail");
        service.Show("saved", key: "save");
        Assert.Equal("saved", host.Current?.Message);
        service.Withdraw("task");
        service.Withdraw("save");
        Assert.Equal("tail", host.Current?.Message);
        host.Dismiss(host.Current!);
        Assert.Empty(host.ActiveSnackbars);
    }

    [Fact]
    public void ReduceMotion_DuringExit_AdvancesImmediatelyAndCancelsExitTimer()
    {
        host.ApplyMotionPreference(false);
        service.Show("one");
        service.Show("two");
        host.Dismiss(host.Current!);
        Assert.True(host.Current!.IsExiting);
        // TestAnimationSetup 将测试进程的退出窗口清零；此处由 gate 控制实际完成时机。
        Assert.Equal(AnimationTimings.ExitAnimationDuration, timers[1].Duration);
        host.ApplyMotionPreference(true);
        Assert.True(timers[1].Token.IsCancellationRequested);
        Assert.Equal("two", host.Current?.Message);
        host.Dispose();
        Assert.True(timers[2].Token.IsCancellationRequested);
        service.Show("late");
        Assert.Null(host.Current);
    }

    public void Dispose() => host.Dispose();
}
