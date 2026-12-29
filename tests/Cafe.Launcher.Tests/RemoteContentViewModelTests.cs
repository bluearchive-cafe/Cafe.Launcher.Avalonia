using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class RemoteContentViewModelTests
{
    private static readonly TimeSpan GateTimeout = TimeSpan.FromSeconds(5);

    [Fact]
    public void Apply_WhenBannersAreRemoved_StopsExistingCarouselTimer()
    {
        using var ctx = CreateContext();
        var settings = new LauncherSettings();
        ctx.ViewModel.Apply(CreateBannerState(2, loop: true), settings, CancellationToken.None);
        Assert.True(ctx.ViewModel.IsCarouselTimerRunning);

        ctx.ViewModel.Apply(new LauncherRemoteState(), settings, CancellationToken.None);
        Assert.False(ctx.ViewModel.IsCarouselTimerRunning);
    }

    [Fact]
    public void Apply_MapsBannerNewsNoticeAndSocialContent()
    {
        using var ctx = CreateContext();
        ctx.ViewModel.Apply(new LauncherRemoteState
        {
            BaseConfig = new BaseConfigResponse { NoticePopOpen = true, NoticeContent = "launcher notice" },
            OperationsResource = new OperationsResourceResponse
            {
                OperationsResourceOpen = true,
                BannerLoop = false,
                OperationsBannerList = [new OperationsBannerItem { BannerImg = "", JumpUrl = "https://banner.example.invalid" }],
                NewsList = new NewsListEnvelope
                {
                    Code = 0,
                    Data = new NewsListData
                    {
                        News = [new NewsTypeItem { TypeLabel = "News", Rows = [new NewsRowItem { Title = "News title", Link = "https://news.example.invalid", PublishTime = 1_700_000_000_000 }] }]
                    }
                },
                NoticeList = [new NoticeTypeItem { NoticeType = "Notice", NoticeDetailList = [new NoticeDetailItem { NoticeTitle = "Notice title", NoticeTime = "2026/06/22", JumpUrl = "https://notice.example.invalid" }] }]
            },
            SocialMediaResource = new SocialMediaResourceResponse
            {
                SocialMediaResourceOpen = true,
                SocialMediaResourceList = [new SocialMediaResourceItem { SocialMediaChannel = "YouTube", JumpUrl = "https://youtube.example.invalid" }],
                ContactCustomerComplaint = true,
                ContactCustomerComplaintType = 2,
                MailCustomerComplaintUrl = "support@example.invalid"
            }
        }, new LauncherSettings(), CancellationToken.None);

        Assert.True(ctx.ViewModel.HasNotice);
        Assert.Single(ctx.ViewModel.BannerItems);
        Assert.Equal(2, ctx.ViewModel.NewsCategories.Count);
        Assert.Equal(2, ctx.ViewModel.NewsCategories.Sum(c => c.Items.Count));
        Assert.Same(ctx.ViewModel.NewsCategories[0], ctx.ViewModel.SelectedNewsCategory);
        Assert.Equal(2, ctx.ViewModel.SocialMediaItems.Count);
        Assert.Equal("Youtube", ctx.ViewModel.SocialMediaItems[0].SocialIconKind);
        Assert.Equal("mailto:support@example.invalid", ctx.ViewModel.SocialMediaItems[1].Url);
        Assert.True(ctx.ViewModel.HasRemoteContent);
        Assert.True(ctx.ViewModel.IsPanelVisible);
    }

    [Fact]
    public void Apply_LimitsEachNewsCategoryToFiftyItems()
    {
        using var ctx = CreateContext();
        ctx.ViewModel.Apply(new LauncherRemoteState
        {
            OperationsResource = new OperationsResourceResponse
            {
                NewsList = new NewsListEnvelope
                {
                    Code = 0,
                    Data = new NewsListData { News = [new NewsTypeItem { TypeLabel = "News", Rows = Enumerable.Range(0, 60).Select(i => new NewsRowItem { Title = $"Item {i}" }).ToList() }] }
                }
            }
        }, new LauncherSettings(), CancellationToken.None);

        Assert.Equal(50, ctx.ViewModel.NewsCategories[0].Items.Count);
    }

    [Fact]
    public void BannerCommands_WrapSelectionAndUpdateDots()
    {
        using var ctx = CreateBannerContext(3, loop: false);
        ctx.ViewModel.SelectPreviousBannerCommand.Execute(null);
        Assert.Equal(2, ctx.ViewModel.CarouselSelectedIndex);
        Assert.True(ctx.ViewModel.BannerDots[2].IsActive);

        ctx.ViewModel.SelectNextBannerCommand.Execute(null);
        Assert.Equal(0, ctx.ViewModel.CarouselSelectedIndex);
        Assert.True(ctx.ViewModel.BannerDots[0].IsActive);
    }

    [Fact]
    public void TryAdvanceCarousel_WithoutBanners_KeepsCurrentIndex()
    {
        using var ctx = CreateContext();
        Assert.False(ctx.ViewModel.TryAdvanceCarousel());
        Assert.Equal(0, ctx.ViewModel.CarouselSelectedIndex);
    }

    [Fact]
    public void TryAdvanceCarousel_NextImageLoading_KeepsCurrentBanner()
    {
        using var ctx = CreateBannerContext(2, loop: false);
        ctx.ViewModel.BannerItems[1].MarkImageLoading();
        Assert.False(ctx.ViewModel.TryAdvanceCarousel());
        Assert.Equal(0, ctx.ViewModel.CarouselSelectedIndex);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryAdvanceCarousel_NextImageTerminal_Advances(bool failed)
    {
        using var ctx = CreateBannerContext(2, loop: false);
        if (failed) ctx.ViewModel.BannerItems[1].MarkImageLoadFailed();
        else ctx.ViewModel.BannerItems[1].MarkImageLoaded();

        Assert.True(ctx.ViewModel.TryAdvanceCarousel());
        Assert.Equal(1, ctx.ViewModel.CarouselSelectedIndex);
    }

    [Fact]
    public void TryAdvanceCarousel_WrapsToLoadingFirstImage_KeepsCurrentBanner()
    {
        using var ctx = CreateBannerContext(2, loop: false);
        ctx.ViewModel.BannerItems[1].MarkImageLoaded();
        ctx.ViewModel.BannerItems[0].MarkImageLoading();
        ctx.ViewModel.CarouselSelectedIndex = 1;

        Assert.False(ctx.ViewModel.TryAdvanceCarousel());
        Assert.Equal(1, ctx.ViewModel.CarouselSelectedIndex);
    }

    [Fact]
    public void CarouselPageText_WithMultipleBanners_UsesCompactLocalizedFormat()
    {
        using var ctx = CreateBannerContext(2, loop: false, language: LauncherLanguages.English);
        Assert.Equal("1 / 2", ctx.ViewModel.CarouselPageText);
        ctx.ViewModel.SelectNextBannerCommand.Execute(null);
        Assert.Equal("2 / 2", ctx.ViewModel.CarouselPageText);
    }

    [Fact]
    public void BannerPointerHover_PausesAndResumesTimerImmediately()
    {
        using var ctx = CreateBannerContext(2, loop: true);
        ctx.ViewModel.SetBannerPointerOver(true);
        Assert.True(ctx.ViewModel.IsCarouselPaused);
        Assert.False(ctx.ViewModel.IsCarouselTimerRunning);

        ctx.ViewModel.SetBannerPointerOver(false);
        Assert.False(ctx.ViewModel.IsCarouselPaused);
        Assert.True(ctx.ViewModel.IsCarouselTimerRunning);
    }

    [Fact]
    public void BannerFocusAndPointerPauseSourcesRemainActiveUntilBothLeave()
    {
        using var ctx = CreateBannerContext(2, loop: true);
        ctx.ViewModel.SetBannerPointerOver(true);
        ctx.ViewModel.SetBannerFocusWithin(true);
        ctx.ViewModel.SetBannerPointerOver(false);
        Assert.True(ctx.ViewModel.IsCarouselPaused);
        Assert.False(ctx.ViewModel.IsCarouselTimerRunning);

        ctx.ViewModel.SetBannerFocusWithin(false);
        Assert.False(ctx.ViewModel.IsCarouselPaused);
        Assert.True(ctx.ViewModel.IsCarouselTimerRunning);
    }

    [Fact]
    public void BannerPointerExited_WithSuppressedControls_HidesVisualsUntilNextFocusOrHover()
    {
        using var ctx = CreateBannerContext(2, loop: true);
        ctx.ViewModel.SetBannerPointerOver(true);
        ctx.ViewModel.SetBannerFocusWithin(true);
        ctx.ViewModel.SetBannerPointerOver(false, hideControls: true);
        Assert.True(ctx.ViewModel.IsCarouselPaused);
        Assert.False(ctx.ViewModel.IsBannerInteractionActive);

        ctx.ViewModel.SetBannerFocusWithin(true);
        Assert.True(ctx.ViewModel.IsBannerInteractionActive);
        Assert.True(ctx.ViewModel.IsCarouselPaused);

        ctx.ViewModel.SetBannerFocusWithin(false);
        Assert.False(ctx.ViewModel.IsBannerInteractionActive);
        Assert.False(ctx.ViewModel.IsCarouselPaused);
        Assert.True(ctx.ViewModel.IsCarouselTimerRunning);
    }

    [Fact]
    public void BannerPointerExited_WhenNotFocused_ResumesCarouselAndHidesControls()
    {
        using var ctx = CreateBannerContext(2, loop: true);
        ctx.ViewModel.SetBannerPointerOver(true);
        ctx.ViewModel.SetBannerPointerOver(false, hideControls: true);
        Assert.False(ctx.ViewModel.IsCarouselPaused);
        Assert.False(ctx.ViewModel.IsBannerInteractionActive);
        Assert.True(ctx.ViewModel.IsCarouselTimerRunning);
    }

    [Fact]
    public void ApplyMotionPreference_ReducedPausesAutomaticCarouselAndUsesZeroDurationSlide()
    {
        using var ctx = CreateBannerContext(2, loop: true);
        ctx.ViewModel.ApplyMotionPreference(true);
        Assert.False(ctx.ViewModel.IsCarouselTimerRunning);
        Assert.True(ctx.ViewModel.IsCarouselPaused);
        Assert.Equal(TimeSpan.Zero, CarouselTransition(ctx).Duration);

        ctx.ViewModel.SelectNextBannerCommand.Execute(null);
        Assert.Equal(1, ctx.ViewModel.CarouselSelectedIndex);
    }

    [Fact]
    public void ApplyMotionPreference_WhenReduced_OverridesBannerInteraction()
    {
        using var ctx = CreateBannerContext(2, loop: true);
        ctx.ViewModel.ApplyMotionPreference(true);
        ctx.ViewModel.SetBannerPointerOver(true);
        ctx.ViewModel.SetBannerPointerOver(false);

        Assert.True(ctx.ViewModel.IsCarouselPaused);
        Assert.False(ctx.ViewModel.IsCarouselTimerRunning);
        Assert.Equal(TimeSpan.Zero, CarouselTransition(ctx).Duration);
    }

    [Fact]
    public void ApplyMotionPreference_FullAfterReduced_ResumesCarouselWhenPointerIsOutside()
    {
        using var ctx = CreateBannerContext(2, loop: true);
        ctx.ViewModel.ApplyMotionPreference(true);
        ctx.ViewModel.ApplyMotionPreference(false);

        Assert.False(ctx.ViewModel.IsCarouselPaused);
        Assert.True(ctx.ViewModel.IsCarouselTimerRunning);
        Assert.Equal(TimeSpan.FromMilliseconds(250), CarouselTransition(ctx).Duration);
    }

    [Theory]
    [InlineData(MotionModes.Full, false)]
    [InlineData(MotionModes.System, true)]
    public void ApplyMotionPreference_FullOrSystemEffectiveStateRestoresTransitionAndCarousel(string motionMode, bool systemAnimationsEnabled)
    {
        using var ctx = CreateBannerContext(2, loop: true);
        ctx.ViewModel.ApplyMotionPreference(true);
        ctx.ViewModel.ApplyMotionPreference(MotionSettingsResolver.ShouldReduceMotion(motionMode, systemAnimationsEnabled));

        Assert.False(ctx.ViewModel.IsCarouselPaused);
        Assert.True(ctx.ViewModel.IsCarouselTimerRunning);
        Assert.Equal(TimeSpan.FromMilliseconds(250), CarouselTransition(ctx).Duration);
    }

    [Fact]
    public void BannerNavigation_SetsAndClearsDirectionalSlideMode()
    {
        using var ctx = CreateBannerContext(2, loop: true);

        ctx.ViewModel.SelectNextBannerCommand.Execute(null);
        Assert.Equal(BannerCarouselTransition.CarouselSlideMode.Forward, CarouselTransition(ctx).PendingSlide);

        ctx.ViewModel.SelectPreviousBannerCommand.Execute(null);
        Assert.Equal(BannerCarouselTransition.CarouselSlideMode.Backward, CarouselTransition(ctx).PendingSlide);

        Assert.True(ctx.ViewModel.TryAdvanceCarousel());
        Assert.Equal(BannerCarouselTransition.CarouselSlideMode.Fade, CarouselTransition(ctx).PendingSlide);
    }

    [Fact]
    public void SelectedNewsCategory_CanBeChangedForTabControlSelection()
    {
        using var ctx = CreateContext();
        ctx.ViewModel.Apply(new LauncherRemoteState
        {
            OperationsResource = new OperationsResourceResponse
            {
                NoticeList =
                [
                    new NoticeTypeItem { NoticeType = "A", NoticeDetailList = [new NoticeDetailItem { NoticeTitle = "A1" }] },
                    new NoticeTypeItem { NoticeType = "B", NoticeDetailList = [new NoticeDetailItem { NoticeTitle = "B1" }] }
                ]
            }
        }, new LauncherSettings(), CancellationToken.None);

        var second = ctx.ViewModel.NewsCategories[1];
        ctx.ViewModel.SelectedNewsCategory = second;
        Assert.Same(second, ctx.ViewModel.SelectedNewsCategory);
    }

    [Fact]
    public void LoadingAndVisibility_RespectUserSetting()
    {
        using var ctx = CreateContext();
        ctx.ViewModel.BeginLoading(showRemoteContentCard: true);
        Assert.True(ctx.ViewModel.IsPanelVisible);
        Assert.True(ctx.ViewModel.IsLoading);

        ctx.ViewModel.EndLoading();
        Assert.False(ctx.ViewModel.IsPanelVisible);

        ctx.ViewModel.Apply(new LauncherRemoteState { BaseConfig = new BaseConfigResponse { NoticePopOpen = true, NoticeContent = "notice" } },
            new LauncherSettings { ShowRemoteContentCard = false }, CancellationToken.None);
        Assert.False(ctx.ViewModel.HasRemoteContent);
        Assert.False(ctx.ViewModel.IsPanelVisible);
    }

    [Fact]
    public void SetLoadError_WhenRemoteContentIsEnabled_KeepsPanelVisibleAfterLoading()
    {
        using var ctx = CreateContext();
        ctx.ViewModel.BeginLoading(showRemoteContentCard: true);
        ctx.ViewModel.SetLoadError(true);
        ctx.ViewModel.EndLoading();
        Assert.True(ctx.ViewModel.HasLoadError);
        Assert.True(ctx.ViewModel.IsPanelVisible);
    }

    [Fact]
    public void OpenExternalUrlCommand_ForwardsExactUrl()
    {
        using var ctx = CreateContext();
        string? opened = null;
        ctx.ViewModel.OpenExternalUrlRequested = value => opened = value;
        ctx.ViewModel.OpenExternalUrlCommand.Execute("https://example.invalid");
        Assert.Equal("https://example.invalid", opened);
    }

    [Theory]
    [InlineData("Twitter", "Twitter")]
    [InlineData("x", "Twitter")]
    [InlineData("pixiv", "Palette")]
    [InlineData("Discord", "Discord")]
    [InlineData("unknown", "Link")]
    [InlineData(null, "Link")]
    public void ResolveSocialIconKind_MapsKnownChannels(string? channel, string expected) =>
        Assert.Equal(expected, RemoteContentViewModel.ResolveSocialIconKind(channel));

    [Theory]
    [InlineData(0, "https://support.example.invalid")]
    [InlineData(1, "")]
    [InlineData(2, "mailto:support@example.invalid")]
    public void ResolveContactUrl_MapsConfiguredContactType(int type, string expected) =>
        Assert.Equal(expected, RemoteContentViewModel.ResolveContactUrl(new SocialMediaResourceResponse
        {
            ContactCustomerComplaintType = type,
            WebCustomerComplaintUrl = "https://support.example.invalid",
            MailCustomerComplaintUrl = "support@example.invalid"
        }));

    [Theory]
    [InlineData("https://example.invalid/page", "https://example.invalid/page")]
    [InlineData("http://example.invalid/page", "http://example.invalid/page")]
    [InlineData("mailto:support@example.invalid", "mailto:support@example.invalid")]
    [InlineData("file:///C:/Windows/System32/cmd.exe", "")]
    [InlineData("cmd://calc", "")]
    [InlineData("javascript:alert(1)", "")]
    [InlineData("not a url", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void SanitizeLinkUrl_AllowsOnlyWebAndMailtoSchemes(string? input, string expected) =>
        Assert.Equal(expected, RemoteContentViewModel.SanitizeLinkUrl(input));

    [Theory]
    [InlineData("https://example.invalid/banner.png", "https://example.invalid/banner.png")]
    [InlineData("mailto:support@example.invalid", "")]
    [InlineData("file:///C:/Windows/System32/cmd.exe", "")]
    [InlineData(null, "")]
    public void SanitizeImageUrl_AllowsOnlyHttpSchemes(string? input, string expected) =>
        Assert.Equal(expected, RemoteContentViewModel.SanitizeImageUrl(input));

    [Fact]
    public void FormatUnixMilliseconds_WhenValueIsInvalid_ReturnsTypeLabel()
    {
        Assert.Equal("News", RemoteContentViewModel.FormatUnixMilliseconds(0, "News"));
        Assert.Equal("News", RemoteContentViewModel.FormatUnixMilliseconds(long.MaxValue, "News"));
    }

    [Fact]
    public void CarouselTimerTick_WhenRunning_AdvancesAndStopsAfterManualStop()
    {
        using var ctx = CreateSeamedContext();
        ctx.ViewModel.Apply(CreateBannerState(2, loop: true), new LauncherSettings(), CancellationToken.None);

        Assert.True(ctx.Timer.IsRunning);
        ctx.Timer.Fire();
        Assert.Equal(1, ctx.ViewModel.CarouselSelectedIndex);

        ctx.ViewModel.StopCarouselTimer();
        ctx.Timer.Fire();
        Assert.Equal(1, ctx.ViewModel.CarouselSelectedIndex);
    }

    [Fact]
    public async Task ManualNavigation_AfterResumeDelay_RestartsCarouselTimer()
    {
        using var ctx = CreateSeamedContext();
        ctx.ViewModel.Apply(CreateBannerState(2, loop: true), new LauncherSettings(), CancellationToken.None);

        ctx.ViewModel.SelectNextBannerCommand.Execute(null);
        Assert.False(ctx.Timer.IsRunning);
        ctx.Delay.Gates[0].TrySetResult();
        await WaitUntil(() => ctx.Timer.IsRunning);
        Assert.Equal(1, ctx.ViewModel.CarouselSelectedIndex);
    }

    [Fact]
    public async Task ManualNavigation_WhenPausedWithinResumeWindow_CancelsResume()
    {
        using var ctx = CreateSeamedContext();
        ctx.ViewModel.Apply(CreateBannerState(2, loop: true), new LauncherSettings(), CancellationToken.None);

        ctx.ViewModel.SelectNextBannerCommand.Execute(null);
        ctx.ViewModel.SetBannerPointerOver(true);
        await WaitUntil(() => ctx.Delay.CancelledCount >= 1);
        ctx.Delay.Gates[0].TrySetResult();
        Assert.True(ctx.ViewModel.IsCarouselPaused);
        Assert.False(ctx.Timer.IsRunning);
    }

    [Fact]
    public async Task ManualNavigation_SecondNavigation_SupersedesFirstResumeDelay()
    {
        using var ctx = CreateSeamedContext();
        ctx.ViewModel.Apply(CreateBannerState(2, loop: true), new LauncherSettings(), CancellationToken.None);

        ctx.ViewModel.SelectNextBannerCommand.Execute(null);
        var firstResumeTask = ctx.ViewModel.CarouselResumeTask;
        ctx.ViewModel.SelectPreviousBannerCommand.Execute(null);
        Assert.False(ctx.Timer.IsRunning);

        await WaitUntil(() => ctx.Delay.CancelledCount >= 1);
        ctx.Delay.Gates[0].TrySetResult();
        await firstResumeTask.WaitAsync(GateTimeout);
        Assert.False(ctx.Timer.IsRunning);

        ctx.Delay.Gates[1].TrySetResult();
        await WaitUntil(() => ctx.Timer.IsRunning);
    }

    [Fact]
    public void SetWindowVisible_TogglesCarouselWithoutRestartingWhilePaused()
    {
        using var ctx = CreateSeamedContext();
        ctx.ViewModel.Apply(CreateBannerState(2, loop: true), new LauncherSettings(), CancellationToken.None);
        Assert.True(ctx.Timer.IsRunning);

        ctx.ViewModel.SetWindowVisible(false);
        Assert.False(ctx.Timer.IsRunning);
        ctx.Timer.Fire();
        Assert.Equal(0, ctx.ViewModel.CarouselSelectedIndex);

        ctx.ViewModel.SetWindowVisible(true);
        Assert.True(ctx.Timer.IsRunning);

        ctx.ViewModel.SetWindowVisible(false);
        ctx.ViewModel.SetBannerPointerOver(true);
        ctx.ViewModel.SetWindowVisible(true);
        Assert.False(ctx.Timer.IsRunning);
    }

    [Fact]
    public async Task SetWindowVisible_WhenHiddenDuringManualResumeDelay_DoesNotRestartUntilVisible()
    {
        using var ctx = CreateSeamedContext();
        ctx.ViewModel.Apply(CreateBannerState(2, loop: true), new LauncherSettings(), CancellationToken.None);

        ctx.ViewModel.SelectNextBannerCommand.Execute(null);
        Assert.False(ctx.Timer.IsRunning);
        ctx.ViewModel.SetWindowVisible(false);

        ctx.Delay.Gates[0].TrySetResult();
        await ctx.ViewModel.CarouselResumeTask.WaitAsync(GateTimeout);
        Assert.False(ctx.Timer.IsRunning);

        ctx.ViewModel.SetWindowVisible(true);
        Assert.True(ctx.Timer.IsRunning);
    }

    private static BannerCarouselTransition CarouselTransition(TestContext ctx) =>
        Assert.IsType<BannerCarouselTransition>(ctx.ViewModel.CarouselTransition);

    private static Task WaitUntil(Func<bool> condition) =>
        TestWait.UntilAsync(condition, TimeSpan.FromSeconds(2), "Banner timer state did not settle.");

    private static LauncherRemoteState CreateBannerState(int count, bool loop) => new()
    {
        OperationsResource = new OperationsResourceResponse
        {
            OperationsResourceOpen = true,
            BannerLoop = loop,
            OperationsBannerList = Enumerable.Range(0, count).Select(_ => new OperationsBannerItem()).ToList()
        }
    };

    private static TestContext CreateBannerContext(int count, bool loop, string? language = null)
    {
        var ctx = CreateContext(language);
        ctx.ViewModel.Apply(CreateBannerState(count, loop), new LauncherSettings(), CancellationToken.None);
        return ctx;
    }

    private static TestContext CreateContext(string? language = null)
    {
        var dir = TestDirectory.Create();
        var cache = new RemoteImageStore(new StubRemoteHttpTransport(), new Crc64Service(), dir.DataRoot);
        var localizer = new LocalizationService();
        if (language is not null) localizer.SetLanguage(language);
        return new TestContext(new RemoteContentViewModel(localizer, cache, new LocalDiagnostics(), Task.Delay, new ManualCarouselTimer()), cache, dir);
    }

    private static SeamedContext CreateSeamedContext()
    {
        var dir = TestDirectory.Create();
        var cache = new RemoteImageStore(new StubRemoteHttpTransport(), new Crc64Service(), dir.DataRoot);
        var timer = new ManualCarouselTimer();
        var delay = new GateDelay();
        return new SeamedContext(new RemoteContentViewModel(new LocalizationService(), cache, new LocalDiagnostics(), delay.Wait, timer), timer, delay, cache, dir);
    }

    private sealed record TestContext(RemoteContentViewModel ViewModel, RemoteImageStore Cache, TestDirectory Dir) : IDisposable
    {
        public void Dispose() { ViewModel.Dispose(); Cache.Dispose(); Dir.Dispose(); }
    }

    private sealed record SeamedContext(RemoteContentViewModel ViewModel, ManualCarouselTimer Timer, GateDelay Delay, RemoteImageStore Cache, TestDirectory Dir) : IDisposable
    {
        public void Dispose() { ViewModel.Dispose(); Cache.Dispose(); Dir.Dispose(); }
    }

    private sealed class GateDelay
    {
        private readonly List<TaskCompletionSource> gates = [];
        public IReadOnlyList<TaskCompletionSource> Gates => gates;
        public int CancelledCount { get; private set; }

        public Func<TimeSpan, CancellationToken, Task> Wait => (_, ct) =>
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            gates.Add(gate);
            if (ct.CanBeCanceled) ct.Register(() => { CancelledCount++; gate.TrySetCanceled(ct); });
            return gate.Task;
        };
    }
}
