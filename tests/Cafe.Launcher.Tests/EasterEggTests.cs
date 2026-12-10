using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Testing;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.Tests;

[Collection(GlobalStateTestIsolation.Name)]
public sealed class EasterEggTests
{
    [Theory]
    [InlineData(0, "Midori Launcher")]
    [InlineData(1, "Momoi Launcher")]
    public void ResolveProductName_OnDecemberEighth_ReturnsSpecifiedName(
        int randomIndex,
        string expected)
    {
        var actual = ShellViewModel.ResolveProductName(LauncherProfiles.Cafe.ProductName,
            new DateTime(2026, 12, 8),
            randomIndex);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(2026, 12, 7, false)]
    [InlineData(2026, 12, 8, true)]
    [InlineData(2026, 12, 9, true)]
    [InlineData(2026, 12, 10, true)]
    [InlineData(2026, 12, 11, false)]
    [InlineData(2027, 12, 7, false)]
    [InlineData(2027, 12, 8, true)]
    [InlineData(2027, 12, 9, false)]
    public void IsDecemberEighth_Applies2026LaunchWindowAndStrictDecemberEighthOtherwise(
        int year,
        int month,
        int day,
        bool expected)
    {
        Assert.Equal(expected, ShellViewModel.IsDecemberEighth(new DateTime(year, month, day)));
    }

    [Theory]
    [InlineData(2026, 12, 11)]
    [InlineData(2027, 12, 9)]
    public void ResolveProductName_OutsideDecemberEighth_ReturnsDefaultName(int year, int month, int day)
    {
        var actual = ShellViewModel.ResolveProductName(LauncherProfiles.Cafe.ProductName,
            new DateTime(year, month, day),
            0);

        Assert.Equal(LauncherProfiles.Cafe.ProductName, actual);
    }

    [Theory]
    [InlineData(true, "launcher-background-1208.png")]
    [InlineData(false, "launcher-background.png")]
    public void ResolveBundledBackgroundAsset_FollowsDecemberEighthFlag(
        bool isDecemberEighth,
        string expected)
    {
        Assert.Equal(expected, BackgroundViewModel.ResolveBundledBackgroundAsset(isDecemberEighth));
    }

    [Fact]
    public void CalculateDelayUntilNextLocalMidnight_ReturnsExpectedRemainingDurationAndClampsNearZero()
    {
        Assert.Equal(
            TimeSpan.FromMinutes(1),
            ShellViewModel.CalculateDelayUntilNextLocalMidnight(new DateTime(2026, 12, 7, 23, 59, 0)));
        Assert.Equal(
            TimeSpan.FromHours(24),
            ShellViewModel.CalculateDelayUntilNextLocalMidnight(new DateTime(2026, 12, 8, 0, 0, 0)));
        Assert.Equal(
            ShellViewModel.MinimumDateWatchDelay,
            ShellViewModel.CalculateDelayUntilNextLocalMidnight(new DateTime(2026, 12, 7, 23, 59, 59, 980)));
    }

    [Fact]
    public void ShowDecemberEighthEasterEgg_RequiresFiveConsecutiveTapsWithinWindow_AndTriggersOnlyOnce()
    {
        var now = new DateTime(2026, 12, 8, 10, 0, 0);
        var toasts = new List<ToastNotification>();
        var toastService = new ToastService();
        toastService.ToastRaised += toasts.Add;
        var localizer = new LocalizationService();
        localizer.SetLanguage(LauncherLanguages.SimplifiedChinese);
        using var shell = new ShellViewModel(
            LauncherProfiles.Cafe,
            localizer,
            toastService,
            new PresentationEnvironment { GetLocalNow = () => now });

        var initialProductName = shell.ProductName;
        Assert.True(shell.IsDecemberEighthEasterEggActive);
        Assert.True(shell.CanTriggerDecemberEighthEasterEgg);

        for (var i = 0; i < ShellViewModel.DecemberEighthEasterEggRequiredTaps - 1; i++)
        {
            now = now.AddMilliseconds(500);
            shell.ShowDecemberEighthEasterEggCommand.Execute(null);
            Assert.Empty(toasts);
            Assert.True(shell.CanTriggerDecemberEighthEasterEgg);
        }

        now = now.AddMilliseconds(500);
        shell.ShowDecemberEighthEasterEggCommand.Execute(null);

        var toast = Assert.Single(toasts);
        Assert.Equal(localizer.T(LocalizationKeys.AboutDecemberEighthEasterEgg), toast.Message);
        Assert.Equal(initialProductName, shell.ProductName);
        Assert.True(shell.IsDecemberEighthEasterEggActive);
        Assert.False(shell.CanTriggerDecemberEighthEasterEgg);

        // 触发一次后继续连点不再弹出新 Toast。
        for (var i = 0; i < ShellViewModel.DecemberEighthEasterEggRequiredTaps; i++)
        {
            now = now.AddMilliseconds(200);
            shell.ShowDecemberEighthEasterEggCommand.Execute(null);
        }

        Assert.Single(toasts);
    }

    [Fact]
    public void ShowDecemberEighthEasterEgg_ResetsCountWhenGapExceedsTwoSeconds()
    {
        var now = new DateTime(2026, 12, 8, 10, 0, 0);
        var toasts = new List<ToastNotification>();
        var toastService = new ToastService();
        toastService.ToastRaised += toasts.Add;
        var localizer = new LocalizationService();
        using var shell = new ShellViewModel(
            LauncherProfiles.Cafe,
            localizer,
            toastService,
            new PresentationEnvironment { GetLocalNow = () => now });

        for (var i = 0; i < 3; i++)
        {
            now = now.AddSeconds(1);
            shell.ShowDecemberEighthEasterEggCommand.Execute(null);
        }

        // 超过 2 秒窗口后重新从第 1 次起算。
        now = now.AddSeconds(2.1);
        shell.ShowDecemberEighthEasterEggCommand.Execute(null);
        Assert.Empty(toasts);

        for (var i = 0; i < 3; i++)
        {
            now = now.AddSeconds(1);
            shell.ShowDecemberEighthEasterEggCommand.Execute(null);
            Assert.Empty(toasts);
        }

        now = now.AddSeconds(1);
        shell.ShowDecemberEighthEasterEggCommand.Execute(null);
        Assert.Single(toasts);
    }

    [Fact]
    public void RefreshDecemberEighthEasterEggDate_TransitionsIdempotentlyAndResetsOnExit()
    {
        var now = new DateTime(2026, 12, 7, 23, 59, 0);
        var toasts = new List<ToastNotification>();
        var toastService = new ToastService();
        toastService.ToastRaised += toasts.Add;
        var localizer = new LocalizationService();
        using var shell = new ShellViewModel(
            LauncherProfiles.Cafe,
            localizer,
            toastService,
            new PresentationEnvironment { GetLocalNow = () => now });

        Assert.False(shell.IsDecemberEighthEasterEggActive);
        Assert.False(shell.CanTriggerDecemberEighthEasterEgg);
        Assert.Equal(LauncherProfiles.Cafe.ProductName, shell.ProductName);

        // 跨入 12/8。
        now = new DateTime(2026, 12, 8, 0, 0, 1);
        shell.RefreshDecemberEighthEasterEggDate();
        Assert.True(shell.IsDecemberEighthEasterEggActive);
        Assert.True(shell.CanTriggerDecemberEighthEasterEgg);
        var eggProductName = shell.ProductName;
        Assert.Contains(eggProductName, new[] { "Midori Launcher", "Momoi Launcher" });

        // 触发一次彩蛋，再做同日复核：保持幂等，不改产品名、不重新开放触发。
        for (var i = 0; i < ShellViewModel.DecemberEighthEasterEggRequiredTaps; i++)
        {
            now = now.AddMilliseconds(300);
            shell.ShowDecemberEighthEasterEggCommand.Execute(null);
        }
        Assert.Single(toasts);
        Assert.False(shell.CanTriggerDecemberEighthEasterEgg);

        // 2026 宽限期内跨日到 12/9 复核：保持幂等，不改产品名、不重新开放触发。
        now = new DateTime(2026, 12, 9, 12, 0, 0);
        shell.RefreshDecemberEighthEasterEggDate();
        Assert.True(shell.IsDecemberEighthEasterEggActive);
        Assert.Equal(eggProductName, shell.ProductName);
        Assert.False(shell.CanTriggerDecemberEighthEasterEgg);

        // 跨出 2026 宽限期到 12/11：恢复标准产品名并复位触发状态。
        now = new DateTime(2026, 12, 11, 0, 0, 1);
        shell.RefreshDecemberEighthEasterEggDate();
        Assert.False(shell.IsDecemberEighthEasterEggActive);
        Assert.False(shell.CanTriggerDecemberEighthEasterEgg);
        Assert.Equal(LauncherProfiles.Cafe.ProductName, shell.ProductName);

        // 次年再次进入 12/8：重新允许触发一次；12/9 立即退出。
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
        var firstWait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondWait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thirdWaitStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waitCall = 0;

        var environment = new PresentationEnvironment
        {
            GetLocalNow = () => now,
            InvokeOnUiAsync = action =>
            {
                action();
                return Task.CompletedTask;
            },
            DelayUntilDateCheckAsync = (delay, cancellationToken) =>
            {
                observedDelays.Add(delay);
                waitCall++;
                return waitCall switch
                {
                    1 => firstWait.Task.WaitAsync(cancellationToken),
                    2 => secondWait.Task.WaitAsync(cancellationToken),
                    _ => WaitUntilCancelledAsync(thirdWaitStarted, cancellationToken),
                };
            }
        };

        using var shell = new ShellViewModel(
            LauncherProfiles.Cafe,
            new LocalizationService(),
            new ToastService(),
            environment);
        using var cts = new CancellationTokenSource();

        shell.StartDecemberEighthDateWatch(cts.Token);
        Assert.Equal(TimeSpan.FromMinutes(1), Assert.Single(observedDelays));
        Assert.False(shell.IsDecemberEighthEasterEggActive);

        // 跨到 12/8 零点。
        now = new DateTime(2026, 12, 8, 0, 0, 0);
        firstWait.SetResult();
        await TestWait.UntilAsync(
            () => shell.IsDecemberEighthEasterEggActive,
            TimeSpan.FromSeconds(5),
            "December 8 Easter egg activation");
        Assert.Contains(shell.ProductName, new[] { "Midori Launcher", "Momoi Launcher" });

        // 跨出 2026 宽限期到 12/11 零点。
        now = new DateTime(2026, 12, 11, 0, 0, 0);
        secondWait.SetResult();
        await TestWait.UntilAsync(
            () => !shell.IsDecemberEighthEasterEggActive,
            TimeSpan.FromSeconds(5),
            "December 8 Easter egg deactivation");
        Assert.Equal(LauncherProfiles.Cafe.ProductName, shell.ProductName);

        await thirdWaitStarted.Task;
        cts.Cancel();
    }

    [Fact]
    public void RefreshDecemberEighthEasterEggDate_ExitingAfterTrigger_DoesNotTransientlyReenableTrigger()
    {
        var now = new DateTime(2026, 12, 8, 12, 0, 0);
        var observedCanTriggerValues = new List<bool>();
        using var shell = new ShellViewModel(
            LauncherProfiles.Cafe,
            new LocalizationService(),
            new ToastService(),
            new PresentationEnvironment { GetLocalNow = () => now });

        for (var i = 0; i < ShellViewModel.DecemberEighthEasterEggRequiredTaps; i++)
        {
            now = now.AddMilliseconds(300);
            shell.ShowDecemberEighthEasterEggCommand.Execute(null);
        }

        Assert.False(shell.CanTriggerDecemberEighthEasterEgg);
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.CanTriggerDecemberEighthEasterEgg))
            {
                observedCanTriggerValues.Add(shell.CanTriggerDecemberEighthEasterEgg);
            }
        };

        now = new DateTime(2026, 12, 11, 0, 0, 1);
        shell.RefreshDecemberEighthEasterEggDate();

        Assert.False(shell.IsDecemberEighthEasterEggActive);
        Assert.False(shell.CanTriggerDecemberEighthEasterEgg);
        Assert.DoesNotContain(true, observedCanTriggerValues);
    }

    [Fact]
    public async Task StartDecemberEighthDateWatch_WhenWaitThrowsUnexpectedly_ReportsErrorWithoutFaulting()
    {
        var expected = new InvalidOperationException("simulated timer failure");
        var reportedError = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var shell = new ShellViewModel(
            LauncherProfiles.Cafe,
            new LocalizationService(),
            new ToastService(),
            new PresentationEnvironment
            {
                GetLocalNow = static () => new DateTime(2026, 12, 7, 23, 59, 0),
                DelayUntilDateCheckAsync = (_, _) => Task.FromException(expected)
            });

        shell.StartDecemberEighthDateWatch(CancellationToken.None, ex => reportedError.TrySetResult(ex));

        var actual = await reportedError.Task;
        Assert.Same(expected, actual);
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

    private static Task WaitUntilCancelledAsync(TaskCompletionSource started, CancellationToken cancellationToken)
    {
        started.TrySetResult();
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
        return tcs.Task;
    }
}
