using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Testing;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.Tests;

public sealed class SponsorPromptTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Policy_BelowBothThresholds_ReturnsFalse()
    {
        var activity = new ActivityData
        {
            Sessions = SponsorPromptPolicy.MinSessions - 1,
            Seconds = SponsorPromptPolicy.MinPlayTimeSeconds - 1
        };

        Assert.False(SponsorPromptPolicy.ShouldAutoPrompt(activity, SponsorPromptState.Empty, BaseUtc));
    }

    [Fact]
    public void Policy_MeetsSessionThreshold_ReturnsTrue()
    {
        var activity = new ActivityData
        {
            Sessions = SponsorPromptPolicy.MinSessions,
            Seconds = 0
        };

        Assert.True(SponsorPromptPolicy.ShouldAutoPrompt(activity, SponsorPromptState.Empty, BaseUtc));
    }

    [Fact]
    public void Policy_MeetsPlayTimeThreshold_ReturnsTrue()
    {
        var activity = new ActivityData
        {
            Sessions = 1,
            Seconds = SponsorPromptPolicy.MinPlayTimeSeconds
        };

        Assert.True(SponsorPromptPolicy.ShouldAutoPrompt(activity, SponsorPromptState.Empty, BaseUtc));
    }

    [Fact]
    public void Policy_WhenDismissedPermanently_ReturnsFalse()
    {
        var activity = new ActivityData { Sessions = 20, Seconds = 50_000 };
        var state = new SponsorPromptState(DismissedPermanently: true, PromptCount: 1, LastPromptedAtUtc: null);

        Assert.False(SponsorPromptPolicy.ShouldAutoPrompt(activity, state, BaseUtc));
    }

    [Fact]
    public void Policy_WhenMaxAutoPromptsReached_ReturnsFalse()
    {
        var activity = new ActivityData { Sessions = 20, Seconds = 50_000 };
        var state = new SponsorPromptState(
            DismissedPermanently: false,
            PromptCount: SponsorPromptPolicy.MaxAutoPrompts,
            LastPromptedAtUtc: BaseUtc.AddDays(-90));

        Assert.False(SponsorPromptPolicy.ShouldAutoPrompt(activity, state, BaseUtc));
    }

    [Fact]
    public void Policy_RespectsCooldownWindow()
    {
        var activity = new ActivityData { Sessions = 10, Seconds = 20_000 };
        var recentState = new SponsorPromptState(
            DismissedPermanently: false,
            PromptCount: 1,
            LastPromptedAtUtc: BaseUtc - SponsorPromptPolicy.Cooldown + TimeSpan.FromMinutes(1));
        var elapsedState = new SponsorPromptState(
            DismissedPermanently: false,
            PromptCount: 1,
            LastPromptedAtUtc: BaseUtc - SponsorPromptPolicy.Cooldown);

        Assert.False(SponsorPromptPolicy.ShouldAutoPrompt(activity, recentState, BaseUtc));
        Assert.True(SponsorPromptPolicy.ShouldAutoPrompt(activity, elapsedState, BaseUtc));
    }

    [Fact]
    public async Task StateService_MissingFile_ReturnsEmptyState()
    {
        using var directory = TestDirectory.Create();
        using var service = new SponsorPromptStateService(TestDataRoot.ForDirectory(directory.Path));

        var state = await service.ReadAsync();

        Assert.Equal(SponsorPromptState.Empty, state);
    }

    [Fact]
    public async Task StateService_RecordsShownAndPermanentDismissal()
    {
        using var directory = TestDirectory.Create();
        using var service = new SponsorPromptStateService(TestDataRoot.ForDirectory(directory.Path));

        await service.RecordAutoPromptShownAsync(BaseUtc);
        var afterFirst = await service.ReadAsync();
        Assert.False(afterFirst.DismissedPermanently);
        Assert.Equal(1, afterFirst.PromptCount);
        Assert.Equal(BaseUtc, afterFirst.LastPromptedAtUtc);

        await service.RecordAutoPromptShownAsync(BaseUtc.AddDays(31));
        var afterSecond = await service.ReadAsync();
        Assert.Equal(2, afterSecond.PromptCount);
        Assert.Equal(BaseUtc.AddDays(31), afterSecond.LastPromptedAtUtc);

        await service.MarkDismissedPermanentlyAsync();
        await service.MarkDismissedPermanentlyAsync();
        var afterDismiss = await service.ReadAsync();
        Assert.True(afterDismiss.DismissedPermanently);
        Assert.Equal(2, afterDismiss.PromptCount);
    }

    [Theory]
    [InlineData("{not-json")]
    [InlineData("""{"schemaVersion":99,"dismissedPermanently":true,"promptCount":2}""")]
    public async Task StateService_InvalidOrUnknownSchema_DegradesToEmpty(string json)
    {
        using var directory = TestDirectory.Create();
        var dataRoot = TestDataRoot.ForDirectory(directory.Path);
        await File.WriteAllTextAsync(dataRoot.SponsorPromptStatePath, json);
        using var service = new SponsorPromptStateService(dataRoot);

        var state = await service.ReadAsync();

        Assert.Equal(SponsorPromptState.Empty, state);
    }

    [Fact]
    public async Task StateService_NegativePromptCount_NormalizesToZero()
    {
        using var directory = TestDirectory.Create();
        var dataRoot = TestDataRoot.ForDirectory(directory.Path);
        await File.WriteAllTextAsync(
            dataRoot.SponsorPromptStatePath,
            """{"schemaVersion":1,"dismissedPermanently":false,"promptCount":-3,"lastPromptedAtUtc":null}""");
        using var service = new SponsorPromptStateService(dataRoot);

        var state = await service.ReadAsync();

        Assert.Equal(0, state.PromptCount);
    }

    [Fact]
    public async Task DialogViewModel_AutoPromptAndActions_FollowRules()
    {
        using var directory = TestDirectory.Create();
        using var stateService = new SponsorPromptStateService(TestDataRoot.ForDirectory(directory.Path));
        var now = BaseUtc;
        var vm = new SponsorDialogViewModel(
            LauncherProfiles.Cafe,
            stateService,
            new RecordingDiagnostics(),
            invokeOnUiAsync: action =>
            {
                action();
                return Task.CompletedTask;
            },
            getUtcNow: () => now);

        var eligibleActivity = new ActivityData { Sessions = SponsorPromptPolicy.MinSessions, Seconds = 0 };

        // 窗口未处于前台空闲时不弹且不消耗次数。
        var blocked = await vm.TryAutoPromptAsync(eligibleActivity, () => false);
        Assert.False(blocked);
        Assert.False(vm.IsVisible);
        Assert.Equal(0, (await stateService.ReadAsync()).PromptCount);

        // 前台空闲时在首页显示一次提示，用户仍可直接操作启动器。
        var shown = await vm.TryAutoPromptAsync(eligibleActivity, () => true);
        Assert.True(shown);
        Assert.False(vm.IsVisible);
        Assert.True(vm.IsReminderVisible);
        Assert.Equal(1, (await stateService.ReadAsync()).PromptCount);

        // 点击稍后再说仅关闭提示，不永久静默。
        vm.CloseCommand.Execute(null);
        Assert.False(vm.IsReminderVisible);
        Assert.False(vm.IsVisible);
        Assert.False((await stateService.ReadAsync()).DismissedPermanently);

        // 冷却期内不再自动弹出。
        now = BaseUtc.AddDays(10);
        Assert.False(await vm.TryAutoPromptAsync(eligibleActivity, () => true));

        // 满 30 天后再次自动弹出。
        now = BaseUtc.AddDays(30);
        Assert.True(await vm.TryAutoPromptAsync(eligibleActivity, () => true));
        Assert.Equal(2, (await stateService.ReadAsync()).PromptCount);

        // 点击前往赞助：打开官网赞助页并永久静默。
        string? openedUrl = null;
        vm.OpenSponsorPageRequested += url => openedUrl = url;
        await vm.OpenSponsorPageCommand.ExecuteAsync(null);
        Assert.False(vm.IsVisible);
        Assert.Equal(LauncherProfiles.Cafe.SponsorUrl, openedUrl);
        Assert.True((await stateService.ReadAsync()).DismissedPermanently);

        // 永久静默后即使过了冷却期也不再自动弹出，但手动打开始终可用。
        now = BaseUtc.AddDays(90);
        Assert.False(await vm.TryAutoPromptAsync(eligibleActivity, () => true));

        vm.ShowManual();
        Assert.True(vm.IsVisible);
        Assert.False(vm.IsReminderVisible);
    }

    [Fact]
    public async Task DialogViewModel_DismissPermanentlyCommand_PersistsPermanentSilence()
    {
        using var directory = TestDirectory.Create();
        using var stateService = new SponsorPromptStateService(TestDataRoot.ForDirectory(directory.Path));
        var vm = new SponsorDialogViewModel(
            LauncherProfiles.Cafe,
            stateService,
            new RecordingDiagnostics(),
            invokeOnUiAsync: action =>
            {
                action();
                return Task.CompletedTask;
            },
            getUtcNow: () => BaseUtc);

        await vm.TryAutoPromptAsync(new ActivityData { Sessions = 10 }, () => true);
        await vm.DismissPermanentlyCommand.ExecuteAsync(null);

        Assert.False(vm.IsVisible);
        Assert.True((await stateService.ReadAsync()).DismissedPermanently);
    }
}
