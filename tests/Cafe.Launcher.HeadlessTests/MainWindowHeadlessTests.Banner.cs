using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Models;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    private static OperationsResourceResponse TwoBannerResource() => new()
    {
        OperationsResourceOpen = true,
        BannerLoop = false,
        OperationsBannerList =
        [
            new OperationsBannerItem { BannerImg = "", JumpUrl = "https://banner.example.invalid/1" },
            new OperationsBannerItem { BannerImg = "", JumpUrl = "https://banner.example.invalid/2" }
        ]
    };

    [AvaloniaFact]
    public void MainWindow_CarouselTimer_StopsWhenMinimizedOrHiddenAndResumesWhenShown()
    {
        using var context = CreateContext();
        ApplyRemoteState(context, state => state.OperationsResource = new OperationsResourceResponse
        {
            OperationsResourceOpen = true,
            BannerLoop = true,
            OperationsBannerList = [new(), new()]
        });
        Assert.True(context.Window.IsVisible);
        Assert.True(context.ViewModel.RemoteContent.IsCarouselTimerRunning);

        context.Window.WindowState = WindowState.Minimized;
        context.Flush();
        Assert.False(context.ViewModel.RemoteContent.IsCarouselTimerRunning);

        context.Window.WindowState = WindowState.Normal;
        context.Flush();
        Assert.True(context.ViewModel.RemoteContent.IsCarouselTimerRunning);

        context.Window.Hide();
        context.Flush();
        Assert.False(context.Window.IsVisible);
        Assert.False(context.ViewModel.RemoteContent.IsCarouselTimerRunning);

        context.Window.Show();
        context.Flush();
        Assert.True(context.ViewModel.RemoteContent.IsCarouselTimerRunning);
    }

    [AvaloniaFact]
    public void MainWindow_BannerControls_HideAfterPointerLeavesBannerStage()
    {
        using var context = CreateContext();
        ApplyRemoteState(context, state => state.OperationsResource = TwoBannerResource());

        var bannerStage = context.ByClass<Grid>("banner-stage");
        var navButtons = bannerStage.GetVisualDescendants().OfType<Button>().Where(c => c.Classes.Contains("carousel-navigation")).ToArray();
        var edgeGradients = bannerStage.GetVisualDescendants().OfType<Border>().Where(c => c.Classes.Contains("banner-edge-gradient")).ToArray();
        Assert.Equal(2, navButtons.Length);
        Assert.Equal(2, edgeGradients.Length);
        Assert.All(navButtons, b => Assert.Equal(0, b.Opacity));
        Assert.All(edgeGradients, g => Assert.Equal(0, g.Opacity));

        var bannerTopLeft = bannerStage.TranslatePoint(default, context.Window)!.Value;
        context.Window.MouseMove(bannerTopLeft + new Point(bannerStage.Bounds.Width / 2, bannerStage.Bounds.Height / 2), RawInputModifiers.None);
        context.Flush();
        Assert.All(navButtons, b => Assert.Equal(1, b.Opacity));
        Assert.All(edgeGradients, g => Assert.Equal(1, g.Opacity));

        var firstCenter = navButtons[0].TranslatePoint(default, context.Window)!.Value + new Point(navButtons[0].Bounds.Width / 2, navButtons[0].Bounds.Height / 2);
        context.ClickPoint(firstCenter);
        context.Flush();

        context.Window.MouseMove(new Point(0, 0), RawInputModifiers.None);
        context.Flush();
        Assert.All(navButtons, b => Assert.Equal(0, b.Opacity));
        Assert.All(edgeGradients, g => Assert.Equal(0, g.Opacity));
    }

    [AvaloniaFact]
    public void MainWindow_BannerIndicators_AreVisualOnlyAndFollowHoverVisibility()
    {
        using var context = CreateContext();
        ApplyRemoteState(context, state => state.OperationsResource = TwoBannerResource());

        var bannerStage = context.ByClass<Grid>("banner-stage");
        var indicators = bannerStage.GetVisualDescendants().OfType<Grid>().Single(c => c.Classes.Contains("banner-indicators"));
        var dots = indicators.GetVisualDescendants().OfType<Border>().Where(c => c.Classes.Contains("banner-dot")).ToArray();

        Assert.Equal(2, dots.Length);
        Assert.False(indicators.IsHitTestVisible);
        Assert.All(dots, d => Assert.False(d.IsHitTestVisible));
        Assert.DoesNotContain(indicators.GetVisualDescendants().OfType<Button>(), b => b.Classes.Contains("dot"));
        Assert.Equal(0, indicators.Opacity);
        Assert.Equal(12, dots[0].Bounds.Width);
        Assert.Equal(4, dots[1].Bounds.Width);

        var firstDotPos = dots[0].TranslatePoint(default, indicators)!.Value;
        var secondDotPos = dots[1].TranslatePoint(default, indicators)!.Value;
        Assert.Equal(8, secondDotPos.X - (firstDotPos.X + dots[0].Bounds.Width));

        var bannerTopLeft = bannerStage.TranslatePoint(default, context.Window)!.Value;
        context.Window.MouseMove(bannerTopLeft + new Point(bannerStage.Bounds.Width / 2, bannerStage.Bounds.Height / 2), RawInputModifiers.None);
        context.Flush();
        Assert.Equal(1, indicators.Opacity);

        context.Window.MouseMove(new Point(0, 0), RawInputModifiers.None);
        context.Flush();
        Assert.Equal(0, indicators.Opacity);
    }

    [AvaloniaFact]
    public void MainWindow_BannerControls_ShowWhileBannerStageIsFocused()
    {
        using var context = CreateContext();
        ApplyRemoteState(context, state => state.OperationsResource = TwoBannerResource());

        var navButtons = context.ByClass<Grid>("banner-stage").GetVisualDescendants().OfType<Button>()
            .Where(c => c.Classes.Contains("carousel-navigation")).ToArray();
        Assert.Equal(2, navButtons.Length);
        Assert.All(navButtons, b => Assert.Equal(0, b.Opacity));

        navButtons[0].Focus(NavigationMethod.Tab);
        context.Flush();

        Assert.True(context.ViewModel.RemoteContent.IsBannerInteractionActive);
        Assert.True(context.ViewModel.RemoteContent.IsCarouselPaused);
        Assert.All(navButtons, b => Assert.Equal(1, b.Opacity));
    }

    [AvaloniaFact]
    public void MainWindow_BannerLink_WhenPressed_PreservesBannerCompositionBounds()
    {
        using var context = CreateContext();
        ApplyRemoteState(context, state => state.OperationsResource = TwoBannerResource());

        var bannerStage = context.ByClass<Grid>("banner-stage");
        var bannerLink = bannerStage.GetVisualDescendants().OfType<Button>().Single(c => c.Classes.Contains("banner-link"));
        var bannerMedia = bannerStage.GetVisualDescendants().OfType<Border>().Single(c => c.Classes.Contains("banner-media"));
        Assert.Same(bannerLink.Parent, bannerMedia.Parent);
        var center = bannerLink.TranslatePoint(default, context.Window)!.Value + new Point(bannerLink.Bounds.Width / 2, bannerLink.Bounds.Height / 2);
        var initialBounds = bannerMedia.Bounds;

        context.Window.MouseMove(center, RawInputModifiers.None);
        context.Window.MouseDown(center, MouseButton.Left, RawInputModifiers.None);
        context.Flush();
        Assert.Equal(initialBounds, bannerMedia.Bounds);
        context.Window.MouseUp(center, MouseButton.Left, RawInputModifiers.None);
    }

    [AvaloniaFact]
    public void MainWindow_BannerAndNews_JoinWithoutGapAndSquareTheSeamCorners()
    {
        using var context = CreateContext();
        ApplyRemoteState(context, state => state.OperationsResource = new OperationsResourceResponse
        {
            OperationsResourceOpen = true,
            OperationsBannerList = [new OperationsBannerItem { BannerImg = "", JumpUrl = "https://banner.example.invalid/1" }],
            NewsList = SingleCategoryNews("News", 1)
        });

        var bannerFrame = context.ByClass<Border>("banner-frame");
        var bannerCarousel = context.ByClass<Carousel>("banner-carousel");
        var bannerMedia = context.ByClass<Border>("banner-media");
        var newsCard = context.ByClass<Border>("news-card");
        var edgeGradients = context.All<Border>().Where(c => c.Classes.Contains("banner-edge-gradient")).ToArray();

        var joinedUpper = new CornerRadius(12, 12, 0, 0);
        Assert.Equal(joinedUpper, bannerFrame.CornerRadius);
        Assert.Equal(joinedUpper, bannerCarousel.CornerRadius);
        Assert.Equal(joinedUpper, bannerMedia.CornerRadius);
        Assert.Equal(2, edgeGradients.Length);
        Assert.All(edgeGradients, g => Assert.Equal(joinedUpper, g.CornerRadius));
        Assert.Equal(new CornerRadius(0, 0, 12, 12), newsCard.CornerRadius);

        var bannerBottom = bannerFrame.TranslatePoint(new Point(0, bannerFrame.Bounds.Height), context.Window)!.Value;
        var newsTop = newsCard.TranslatePoint(default, context.Window)!.Value;
        Assert.InRange(newsTop.Y - bannerBottom.Y, -0.5, 0.5);

        ApplyRemoteState(context, state => state.OperationsResource = SingleBanner(""));
        Assert.Equal(new CornerRadius(12), context.ByClass<Border>("banner-frame").CornerRadius);
    }

    [AvaloniaFact]
    public void MainWindow_SocialActions_AddTopRightVerticalButtonsInSourceOrder()
    {
        using var context = CreateContext();
        ApplyRemoteState(context, state => state.SocialMediaResource = new SocialMediaResourceResponse
        {
            SocialMediaResourceOpen = true,
            SocialMediaResourceList =
            [
                new SocialMediaResourceItem { SocialMediaChannel = "YouTube", JumpUrl = "https://youtube.example.invalid" },
                new SocialMediaResourceItem { SocialMediaChannel = "Discord", JumpUrl = "https://discord.example.invalid" }
            ]
        });

        var actionButtons = context.All<Button>().Where(c => c.Classes.Contains("social-action")).ToArray();
        var officialSite = Assert.Single(actionButtons, c => c.Classes.Contains("official-site"));
        var itemButtons = actionButtons.Where(c => c.DataContext is RemoteContentItem).ToArray();

        Assert.Equal(2, itemButtons.Length);
        Assert.Equal(["YouTube", "Discord"], itemButtons.Select(b => ((RemoteContentItem)b.DataContext!).Title));
        Assert.DoesNotContain(context.All<Border>(), c => c.Classes.Contains("social-media-card"));
        Assert.All(actionButtons, b =>
        {
            Assert.Equal(36, b.Bounds.Width);
            Assert.Equal(36, b.Bounds.Height);
            AssertControlInsideWindow(b, context.Window);
            Assert.NotNull(AutomationProperties.GetName(b));
        });

        var officialTop = officialSite.TranslatePoint(default, context.Window)!.Value;
        var firstTop = itemButtons[0].TranslatePoint(default, context.Window)!.Value;
        var secondTop = itemButtons[1].TranslatePoint(default, context.Window)!.Value;
        Assert.True(officialTop.X > context.Window.ClientSize.Width / 2);
        Assert.True(officialTop.Y < firstTop.Y && firstTop.Y < secondTop.Y);

        var socialActions = context.ByClass<StackPanel>("social-actions");
        var socialItems = socialActions.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.ItemsSource is not null);
        Assert.True(socialActions.IsEffectivelyVisible && socialItems.IsEffectivelyVisible);

        context.ViewModel.RemoteContent.UpdateRemoteContentVisibility(false);
        context.Flush();
        Assert.True(socialActions.IsEffectivelyVisible);
        Assert.False(socialItems.IsEffectivelyVisible);
        Assert.False(officialSite.IsEffectivelyVisible);

        context.ViewModel.RemoteContent.UpdateRemoteContentVisibility(true);
        context.Flush();
        Assert.True(socialActions.IsEffectivelyVisible && socialItems.IsEffectivelyVisible && officialSite.IsEffectivelyVisible);
    }
}
