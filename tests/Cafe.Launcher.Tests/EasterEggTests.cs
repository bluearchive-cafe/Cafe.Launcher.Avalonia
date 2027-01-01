using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

[Collection(GlobalStateTestIsolation.Name)]
public sealed class EasterEggTests
{
    [Theory]
    [InlineData(0, "Midori Launcher")]
    [InlineData(1, "Momoi Launcher")]
    public void ResolveProductName_OnDecemberEighth_ReturnsSpecifiedName(int randomIndex, string expected) =>
        Assert.Equal(expected, ShellViewModel.ResolveProductName(LauncherProfiles.Cafe.ProductName, new DateTime(2026, 12, 8), randomIndex));

    [Theory]
    [InlineData(2026, 12, 7, false)]
    [InlineData(2026, 12, 8, true)]
    [InlineData(2026, 12, 9, false)]
    [InlineData(2026, 12, 10, false)]
    [InlineData(2026, 12, 11, false)]
    [InlineData(2027, 12, 7, false)]
    [InlineData(2027, 12, 8, true)]
    [InlineData(2027, 12, 9, false)]
    public void IsDecemberEighth_MatchesOnlyDecemberEighthEveryYear(int year, int month, int day, bool expected) =>
        Assert.Equal(expected, ShellViewModel.IsDecemberEighth(new DateTime(year, month, day)));

    [Theory]
    [InlineData(2026, 12, 11)]
    [InlineData(2027, 12, 9)]
    public void ResolveProductName_OutsideDecemberEighth_ReturnsDefaultName(int year, int month, int day) =>
        Assert.Equal(LauncherProfiles.Cafe.ProductName, ShellViewModel.ResolveProductName(LauncherProfiles.Cafe.ProductName, new DateTime(year, month, day), 0));

    [Theory]
    [InlineData(true, "launcher-background-1208.png")]
    [InlineData(false, "launcher-background.png")]
    public void ResolveBundledBackgroundAsset_FollowsDecemberEighthFlag(bool isDecemberEighth, string expected) =>
        Assert.Equal(expected, BackgroundViewModel.ResolveBundledBackgroundAsset(isDecemberEighth));

    [Fact]
    public void CalculateDelayUntilNextLocalMidnight_ReturnsExpectedRemainingDurationAndClampsNearZero()
    {
        Assert.Equal(TimeSpan.FromMinutes(1), ShellViewModel.CalculateDelayUntilNextLocalMidnight(new DateTime(2026, 12, 7, 23, 59, 0)));
        Assert.Equal(TimeSpan.FromHours(24), ShellViewModel.CalculateDelayUntilNextLocalMidnight(new DateTime(2026, 12, 8, 0, 0, 0)));
        Assert.Equal(ShellViewModel.MinimumDateWatchDelay, ShellViewModel.CalculateDelayUntilNextLocalMidnight(new DateTime(2026, 12, 7, 23, 59, 59, 980)));
    }

    [Fact]
    public void ShowDecemberEighthEasterEgg_RequiresFiveConsecutiveTapsWithinWindow_AndTriggersOnlyOnce()
    {
        var now = new DateTime(2026, 12, 8, 10, 0, 0);
        var (shell, snackbars, localizer) = CreateShell(() => now, LauncherLanguages.SimplifiedChinese);
        using var _ = shell;

        var initialProductName = shell.ProductName;
        Assert.True(shell.IsDecemberEighthEasterEggActive);
        Assert.True(shell.CanTriggerDecemberEighthEasterEgg);

        Tap(shell, ref now, TimeSpan.FromMilliseconds(500), ShellViewModel.DecemberEighthEasterEggRequiredTaps - 1, () =>
        {
            Assert.Empty(snackbars);
            Assert.True(shell.CanTriggerDecemberEighthEasterEgg);
        });

        Tap(shell, ref now, TimeSpan.FromMilliseconds(500));

        var snackbar = Assert.Single(snackbars);
        Assert.Equal(localizer.T(LocalizationKeys.AboutDecemberEighthEasterEgg), snackbar.Message);
        Assert.Equal(initialProductName, shell.ProductName);
        Assert.True(shell.IsDecemberEighthEasterEggActive);
        Assert.False(shell.CanTriggerDecemberEighthEasterEgg);

        Tap(shell, ref now, TimeSpan.FromMilliseconds(200), ShellViewModel.DecemberEighthEasterEggRequiredTaps);
        Assert.Single(snackbars);
    }

    [Fact]
    public void ShowDecemberEighthEasterEgg_ResetsCountWhenGapExceedsTwoSeconds()
    {
        var now = new DateTime(2026, 12, 8, 10, 0, 0);
        var (shell, snackbars, _) = CreateShell(() => now);
        using var _ = shell;

        Tap(shell, ref now, TimeSpan.FromSeconds(1), 3);
        Tap(shell, ref now, TimeSpan.FromSeconds(2.1));
        Assert.Empty(snackbars);

        Tap(shell, ref now, TimeSpan.FromSeconds(1), 3, () => Assert.Empty(snackbars));
        Tap(shell, ref now, TimeSpan.FromSeconds(1));
        Assert.Single(snackbars);
    }

    [Fact]
    public void RefreshDecemberEighthEasterEggDate_TransitionsIdempotentlyAndResetsOnExit()
    {
        var now = new DateTime(2026, 12, 7, 23, 59, 0);
        var (shell, snackbars, _) = CreateShell(() => now);
        using var _ = shell;

        Assert.False(shell.IsDecemberEighthEasterEggActive);
        Assert.False(shell.CanTriggerDecemberEighthEasterEgg);
        Assert.Equal(LauncherProfiles.Cafe.ProductName, shell.ProductName);

        now = new DateTime(2026, 12, 8, 0, 0, 1);
        shell.RefreshDecemberEighthEasterEggDate();
        Assert.True(shell.IsDecemberEighthEasterEggActive);
        Assert.True(shell.CanTriggerDecemberEighthEasterEgg);
        var eggProductName = shell.ProductName;
        Assert.Contains(eggProductName, new[] { "Midori Launcher", "Momoi Launcher" });

        Tap(shell, ref now, TimeSpan.FromMilliseconds(300), ShellViewModel.DecemberEighthEasterEggRequiredTaps);
        Assert.Single(snackbars);
        Assert.False(shell.CanTriggerDecemberEighthEasterEgg);

        now = new DateTime(2026, 12, 8, 12, 0, 0);
        shell.RefreshDecemberEighthEasterEggDate();
        Assert.True(shell.IsDecemberEighthEasterEggActive);
        Assert.Equal(eggProductName, shell.ProductName);
        Assert.False(shell.CanTriggerDecemberEighthEasterEgg);

        now = new DateTime(2026, 12, 9, 0, 0, 1);
        shell.RefreshDecemberEighthEasterEggDate();
        Assert.False(shell.IsDecemberEighthEasterEggActive);
        Assert.False(shell.CanTriggerDecemberEighthEasterEgg);
        Assert.Equal(LauncherProfiles.Cafe.ProductName, shell.ProductName);

        now = new DateTime(2027, 12, 8, 0, 0, 1);
        shell.RefreshDecemberEighthEasterEggDate();
        Assert.True(shell.IsDecemberEighthEasterEggActive);
        Assert.True(shell.CanTriggerDecemberEighthEasterEgg);

        now = new DateTime(2027, 12, 9, 0, 0, 1);
        shell.RefreshDecemberEighthEasterEggDate();
        Assert.False(shell.IsDecemberEighthEasterEggActive);
        Assert.Equal(LauncherProfiles.Cafe.ProductName, shell.ProductName);
    }

    [Fact]
    public async Task StartDecemberEighthDateWatch_CrossesMidnightAndCancelsCleanly()
    {
        var now = new DateTime(2026, 12, 7, 23, 59, 0);
        var observedDelays = new List<TimeSpan>();
        TaskCompletionSource firstWait = new(TaskCreationOptions.RunContinuationsAsynchronously),
            secondWait = new(TaskCreationOptions.RunContinuationsAsynchronously),
            thirdWaitStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var waitCall = 0;

        var (shell, _, _) = CreateShell(() => now, inlineUi: true, delayAsync: (delay, ct) =>
        {
            observedDelays.Add(delay);
            return (++waitCall) switch
            {
                1 => firstWait.Task.WaitAsync(ct),
                2 => secondWait.Task.WaitAsync(ct),
                _ => WaitUntilCancelledAsync(thirdWaitStarted, ct),
            };
        });
        using var _ = shell;
        using var cts = new CancellationTokenSource();

        shell.StartDecemberEighthDateWatch(cts.Token);
        Assert.Equal(TimeSpan.FromMinutes(1), Assert.Single(observedDelays));
        Assert.False(shell.IsDecemberEighthEasterEggActive);

        now = new DateTime(2026, 12, 8, 0, 0, 0);
        firstWait.SetResult();
        await TestWait.UntilAsync(() => shell.IsDecemberEighthEasterEggActive, TimeSpan.FromSeconds(5), "December 8 Easter egg activation");
        Assert.Contains(shell.ProductName, new[] { "Midori Launcher", "Momoi Launcher" });

        now = new DateTime(2026, 12, 9, 0, 0, 0);
        secondWait.SetResult();
        await TestWait.UntilAsync(() => !shell.IsDecemberEighthEasterEggActive, TimeSpan.FromSeconds(5), "December 8 Easter egg deactivation");
        Assert.Equal(LauncherProfiles.Cafe.ProductName, shell.ProductName);

        await thirdWaitStarted.Task;
        cts.Cancel();
    }

    [Fact]
    public void RefreshDecemberEighthEasterEggDate_ExitingAfterTrigger_DoesNotTransientlyReenableTrigger()
    {
        var now = new DateTime(2026, 12, 8, 12, 0, 0);
        var observed = new List<bool>();
        var (shell, _, _) = CreateShell(() => now);
        using var _ = shell;

        Tap(shell, ref now, TimeSpan.FromMilliseconds(300), ShellViewModel.DecemberEighthEasterEggRequiredTaps);
        Assert.False(shell.CanTriggerDecemberEighthEasterEgg);
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.CanTriggerDecemberEighthEasterEgg)) { observed.Add(shell.CanTriggerDecemberEighthEasterEgg); }
        };

        now = new DateTime(2026, 12, 9, 0, 0, 1);
        shell.RefreshDecemberEighthEasterEggDate();

        Assert.False(shell.IsDecemberEighthEasterEggActive);
        Assert.False(shell.CanTriggerDecemberEighthEasterEgg);
        Assert.DoesNotContain(true, observed);
    }

    [Fact]
    public async Task StartDecemberEighthDateWatch_WhenWaitThrowsUnexpectedly_ReportsErrorWithoutFaulting()
    {
        var expected = new InvalidOperationException("simulated timer failure");
        var reportedError = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (shell, _, _) = CreateShell(static () => new DateTime(2026, 12, 7, 23, 59, 0), delayAsync: (_, _) => Task.FromException(expected));
        using var _ = shell;

        shell.StartDecemberEighthDateWatch(CancellationToken.None, ex => reportedError.TrySetResult(ex));

        Assert.Same(expected, await reportedError.Task);
    }

    [Theory]
    [InlineData(LauncherLanguages.SimplifiedChinese)]
    [InlineData(LauncherLanguages.TraditionalChinese)]
    [InlineData(LauncherLanguages.Japanese)]
    [InlineData(LauncherLanguages.English)]
    public void AboutDecemberEighthEasterEgg_ResolvesNonEmptyTextInAllLanguages(string language)
    {
        var localizer = new LocalizationService();
        localizer.SetLanguage(language);
        var message = localizer.T(LocalizationKeys.AboutDecemberEighthEasterEgg);

        Assert.False(string.IsNullOrWhiteSpace(message));
        Assert.NotEqual(nameof(LocalizationKeys.AboutDecemberEighthEasterEgg), message);
    }

    private static (ShellViewModel Shell, List<SnackbarMessage> Snackbars, LocalizationService Localizer) CreateShell(
        Func<DateTime> getNow,
        string? language = null,
        bool inlineUi = false,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        var snackbars = new List<SnackbarMessage>();
        var snackbarService = new SnackbarService();
        snackbarService.MessageEnqueued += snackbars.Add;
        var localizer = new LocalizationService();
        if (language is not null) { localizer.SetLanguage(language); }
        var env = new PresentationEnvironment { GetLocalNow = getNow };
        if (inlineUi) { env = env with { InvokeOnUiAsync = static action => { action(); return Task.CompletedTask; } }; }
        if (delayAsync is not null) { env = env with { DelayUntilDateCheckAsync = delayAsync }; }
        return (new ShellViewModel(LauncherProfiles.Cafe, localizer, snackbarService, env, new DiskSpaceService()), snackbars, localizer);
    }

    private static void Tap(ShellViewModel shell, ref DateTime now, TimeSpan step, int count = 1, Action? afterEach = null)
    {
        for (var i = 0; i < count; i++)
        {
            now += step;
            shell.ShowDecemberEighthEasterEggCommand.Execute(null);
            afterEach?.Invoke();
        }
    }

    private static Task WaitUntilCancelledAsync(TaskCompletionSource started, CancellationToken cancellationToken)
    {
        started.TrySetResult();
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
        return tcs.Task;
    }
}
