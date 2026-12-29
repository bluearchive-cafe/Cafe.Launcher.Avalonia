using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Animation;
using Avalonia.Threading;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cafe.Launcher.UI.ViewModels;

internal partial class RemoteContentViewModel : ObservableObject, IDisposable, ILanguageAwarePresentation
{
    private readonly LocalizationService localizer;
    private readonly IRemoteImageStore remoteImageStore;
    private readonly BannerImagePreloader bannerImagePreloader;
    private readonly BannerCarouselController carouselController;
    private BannerCarouselTransition bannerTransition = new(MotionTokens.NormalDuration);
    private bool showRemoteContentCard = true;
    private bool disposed;

    [ObservableProperty]
    private string noticeText = "";

    [ObservableProperty]
    private bool hasNotice;

    [ObservableProperty]
    private bool hasBannerItems;

    [ObservableProperty]
    private bool hasNewsItems;

    [ObservableProperty]
    private bool hasSocialMediaItems;

    [ObservableProperty]
    private bool hasRemoteContent;

    [ObservableProperty]
    private bool isPanelVisible;

    [ObservableProperty]
    private bool isLoading;

    [ObservableProperty]
    private bool hasLoadError;

    [ObservableProperty]
    private int carouselSelectedIndex;

    [ObservableProperty]
    private bool bannerIsLooping = true;

    [ObservableProperty]
    private bool isCarouselPaused;

    [ObservableProperty]
    private bool isBannerInteractionActive;

    [ObservableProperty]
    private string carouselPageText = "";

    [ObservableProperty]
    private bool hasMultipleBanners;

    [ObservableProperty]
    private int bannerIntervalMs = 5000;

    [ObservableProperty]
    private IPageTransition carouselTransition = null!;

    [ObservableProperty]
    private NewsCategory? selectedNewsCategory;

    public ObservableCollection<BannerDot> BannerDots { get; } = [];

    public ObservableCollection<RemoteContentItem> BannerItems { get; } = [];

    public ObservableCollection<NewsCategory> NewsCategories { get; } = [];

    public ObservableCollection<RemoteContentItem> SocialMediaItems { get; } = [];

    public Action<string?>? OpenExternalUrlRequested { get; set; }

    internal bool IsCarouselTimerRunning => carouselController.IsTimerRunning;

    /// <summary>Gets the active manual-navigation resume operation for deterministic synchronization in tests.</summary>
    internal Task CarouselResumeTask => carouselController.ResumeTask;

    /// <summary>Markdown 文档中的远程图片共用启动器图片缓存、代理偏好与传输限制。</summary>
    public Func<string, CancellationToken, Task<byte[]>> MarkdownImageLoader =>
        remoteImageStore.GetCachedOrDownloadImageBytesAsync;

    public RemoteContentViewModel(
        LocalizationService localizer,
        IRemoteImageStore remoteImageStore,
        ILauncherDiagnostics diagnostics,
        PresentationEnvironment environment)
        : this(
            localizer,
            remoteImageStore,
            diagnostics,
            static (delay, cancellationToken) => Task.Delay(delay, cancellationToken),
            environment.CreateCarouselTimer(),
            environment.InvokeOnUiAsync)
    {
    }

    internal RemoteContentViewModel(
        LocalizationService localizer,
        IRemoteImageStore remoteImageStore,
        ILauncherDiagnostics diagnostics,
        Func<TimeSpan, CancellationToken, Task> delayAsync,
        ICarouselTimer carouselTimer,
        Func<Action, Task>? invokeOnUiAsync = null)
    {
        this.localizer = localizer;
        this.remoteImageStore = remoteImageStore;
        var uiDispatcher = invokeOnUiAsync
            ?? (static action => Dispatcher.UIThread.InvokeAsync(action).GetTask());
        bannerImagePreloader = new BannerImagePreloader(remoteImageStore, diagnostics, uiDispatcher);
        carouselController = new BannerCarouselController(
            delayAsync,
            carouselTimer,
            () => BannerIsLooping && BannerItems.Count > 1,
            () => BannerIntervalMs,
            () => TryAdvanceCarousel(),
            (paused, interactionActive) =>
            {
                IsBannerInteractionActive = interactionActive;
                IsCarouselPaused = paused;
            });
        carouselTransition = bannerTransition;
    }

    public void RefreshLocalizedText()
    {
        UpdateCarouselPageText();
        UpdateBannerDotAccessibleNames();
    }

    public void ApplyMotionPreference(bool reduceMotion)
    {
        if (disposed) return;
        bannerTransition = new BannerCarouselTransition(
            reduceMotion ? TimeSpan.Zero : MotionTokens.NormalDuration);
        CarouselTransition = bannerTransition;
        carouselController.SetMotionReduced(reduceMotion);
    }

    public void Apply(LauncherRemoteState remote, LauncherSettings settings, CancellationToken cancellationToken)
    {
        if (disposed) return;
        cancellationToken.ThrowIfCancellationRequested();
        carouselController.ResetForContentReload();
        bannerImagePreloader.CancelPending();
        BannerImagePreloader.DisposeBitmaps(BannerItems);
        BannerItems.Clear();
        BannerDots.Clear();
        SocialMediaItems.Clear();
        NewsCategories.Clear();

        var mapped = RemoteContentMapper.Map(remote, localizer);

        if (mapped.BannerIsLooping.HasValue)
        {
            BannerIsLooping = mapped.BannerIsLooping.Value;
        }

        if (mapped.BannerIntervalMs.HasValue)
        {
            BannerIntervalMs = mapped.BannerIntervalMs.Value;
        }

        foreach (var item in mapped.BannerItems)
        {
            BannerItems.Add(item);
        }

        foreach (var dot in mapped.BannerDots)
        {
            BannerDots.Add(dot);
        }

        CarouselSelectedIndex = 0;
        HasMultipleBanners = BannerItems.Count > 1;
        UpdateCarouselPageText();
        if (BannerItems.Count > 0)
        {
            bannerImagePreloader.StartPreload(BannerItems, item => BannerItems.Contains(item));
        }

        foreach (var category in mapped.NewsCategories)
        {
            NewsCategories.Add(category);
        }

        SelectedNewsCategory = NewsCategories.FirstOrDefault();

        foreach (var item in mapped.SocialMediaItems)
        {
            SocialMediaItems.Add(item);
        }

        NoticeText = mapped.NoticeText;
        HasNotice = !string.IsNullOrWhiteSpace(NoticeText);
        HasBannerItems = BannerItems.Count > 0;
        HasNewsItems = NewsCategories.Count > 0;
        HasSocialMediaItems = SocialMediaItems.Count > 0;
        IsLoading = false;
        UpdateRemoteContentVisibility(settings.ShowRemoteContentCard);
        carouselController.UpdatePauseState();
    }

    public void UpdateRemoteContentVisibility(bool showRemoteContentCard)
    {
        this.showRemoteContentCard = showRemoteContentCard;
        var hasContent = HasNotice || HasBannerItems || HasNewsItems || HasSocialMediaItems;
        HasRemoteContent = showRemoteContentCard && hasContent;
        IsPanelVisible = showRemoteContentCard && (IsLoading || hasContent || HasLoadError);
    }

    public void BeginLoading(bool showRemoteContentCard)
    {
        HasLoadError = false;
        IsLoading = showRemoteContentCard;
        UpdateRemoteContentVisibility(showRemoteContentCard);
    }

    public void SetLoadError(bool hasLoadError)
    {
        HasLoadError = hasLoadError;
        UpdateRemoteContentVisibility(showRemoteContentCard);
    }

    public void EndLoading()
    {
        IsLoading = false;
        UpdateRemoteContentVisibility(showRemoteContentCard);
    }

    public void StopCarouselTimer() => carouselController.StopTimer();

    public void StartCarouselTimer() => carouselController.StartTimer();

    /// <summary>
    /// Updates whether the window is currently visible to the user (not hidden and not minimized).
    /// </summary>
    public void SetWindowVisible(bool isVisible) => carouselController.SetWindowVisible(isVisible);

    internal bool TryAdvanceCarousel()
    {
        if (BannerItems.Count == 0)
        {
            return false;
        }

        var next = (CarouselSelectedIndex + 1) % BannerItems.Count;
        if (BannerItems[next].IsImageLoading)
        {
            return false;
        }

        NavigateToBanner(next, BannerCarouselTransition.CarouselSlideMode.Fade);
        return true;
    }

    private void NavigateToBanner(int index, BannerCarouselTransition.CarouselSlideMode slideMode)
    {
        bannerTransition.PendingSlide = slideMode;
        CarouselSelectedIndex = index;
    }

    internal void SetBannerPointerOver(bool isPointerOver, bool hideControls = false) =>
        carouselController.SetPointerOver(isPointerOver, hideControls);

    internal void SetBannerFocusWithin(bool isFocused) =>
        carouselController.SetFocusWithin(isFocused);

    [RelayCommand]
    private void SelectPreviousBanner()
    {
        if (BannerItems.Count == 0)
        {
            return;
        }

        var prev = CarouselSelectedIndex - 1;
        if (prev < 0)
        {
            prev = BannerItems.Count - 1;
        }

        NavigateManuallyTo(prev, backward: true);
    }

    [RelayCommand]
    private void SelectNextBanner()
    {
        if (BannerItems.Count == 0)
        {
            return;
        }

        var next = CarouselSelectedIndex + 1;
        if (next >= BannerItems.Count)
        {
            next = 0;
        }

        NavigateManuallyTo(next, backward: false);
    }

    private void NavigateManuallyTo(int index, bool backward)
    {
        if (disposed
            || index < 0
            || index >= BannerItems.Count)
        {
            return;
        }

        NavigateToBanner(
            index,
            backward
                ? BannerCarouselTransition.CarouselSlideMode.Backward
                : BannerCarouselTransition.CarouselSlideMode.Forward);
        carouselController.NotifyManualNavigation();
    }

    [RelayCommand]
    private void OpenExternalUrl(string? url)
    {
        OpenExternalUrlRequested?.Invoke(url);
    }

    internal static string SanitizeLinkUrl(string? value) =>
        RemoteContentMapper.SanitizeLinkUrl(value);

    internal static string SanitizeImageUrl(string? value) =>
        RemoteContentMapper.SanitizeImageUrl(value);

    public static string FormatUnixMilliseconds(long value, string? typeLabel) =>
        RemoteContentMapper.FormatUnixMilliseconds(value, typeLabel);

    public static string ResolveSocialIconKind(string? channelName) =>
        RemoteContentMapper.ResolveSocialIconKind(channelName);

    public static string ResolveContactSubtitle(SocialMediaResourceResponse social) =>
        RemoteContentMapper.ResolveContactSubtitle(social);

    public static string ResolveContactUrl(SocialMediaResourceResponse social) =>
        RemoteContentMapper.ResolveContactUrl(social);

    partial void OnCarouselSelectedIndexChanged(int value)
    {
        for (var i = 0; i < BannerDots.Count; i++)
        {
            BannerDots[i].IsActive = i == value;
        }

        UpdateCarouselPageText();
    }

    private void UpdateCarouselPageText()
    {
        CarouselPageText = BannerItems.Count > 1
            ? localizer.F(LocalizationKeys.CarouselPage, CarouselSelectedIndex + 1, BannerItems.Count)
            : "";
    }

    private void UpdateBannerDotAccessibleNames()
    {
        for (var i = 0; i < BannerDots.Count; i++)
        {
            BannerDots[i].AccessibleName = localizer.F(LocalizationKeys.CarouselPage, i + 1, BannerItems.Count);
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;

        carouselController.Dispose();
        bannerImagePreloader.Dispose();
        BannerImagePreloader.DisposeBitmaps(BannerItems);
    }
}
