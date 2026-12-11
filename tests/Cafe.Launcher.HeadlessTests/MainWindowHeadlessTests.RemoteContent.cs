using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.HeadlessTests;

public sealed partial class MainWindowHeadlessTests
{
    private static NewsListEnvelope SingleCategoryNews(string typeLabel, int count, string? firstTitle = null) => new()
    {
        Code = 0,
        Data = new NewsListData
        {
            News =
            [
                new NewsTypeItem
                {
                    TypeLabel = typeLabel,
                    Rows = Enumerable.Range(1, count).Select(i => new NewsRowItem
                    {
                        Title = i == 1 && firstTitle is not null ? firstTitle : $"News item {i}",
                        Link = $"https://news.example.invalid/{i}",
                        PublishTime = 1_700_000_000_000 + i
                    }).ToList()
                }
            ]
        }
    };

    [AvaloniaFact]
    public void MainWindow_NewsList_WithMoreThanThreeItems_KeepsAllItemsAccessibleByScrolling()
    {
        using var context = CreateContext();
        const string longTitle =
            "This deliberately long launcher news title must be truncated to one visible line without being clipped by the fixed-height clickable row";
        ApplyRemoteState(context, state => state.OperationsResource = new OperationsResourceResponse
        {
            OperationsResourceOpen = true,
            NewsList = SingleCategoryNews("News", 5, longTitle)
        });

        var viewport = context.ByClass<ScrollViewer>("news-viewport");
        var rowButtons = viewport.GetVisualDescendants().OfType<Button>().Where(c => c.Classes.Contains("news-row")).ToArray();

        Assert.Equal(5, context.ViewModel.RemoteContent.SelectedNewsCategory?.Items.Count);
        Assert.Equal(5, rowButtons.Length);
        Assert.Equal(184, viewport.Viewport.Height);
        Assert.All(rowButtons, r => Assert.Equal(36, r.Bounds.Height));
        Assert.True(viewport.Extent.Height > viewport.Viewport.Height);
        Assert.Equal(longTitle, ToolTip.GetTip(rowButtons[0]));

        var longTitleText = rowButtons[0].GetVisualDescendants().OfType<TextBlock>().Single(c => c.Text == longTitle);
        var longTitleTop = longTitleText.TranslatePoint(default, rowButtons[0])!.Value;
        Assert.Single(longTitleText.TextLayout.TextLines);
        Assert.True(longTitleText.TextLayout.Height <= longTitleText.Bounds.Height);
        Assert.True(longTitleTop.Y >= 0 && longTitleTop.Y + longTitleText.Bounds.Height <= rowButtons[0].Bounds.Height);

        viewport.Offset = new Vector(0, viewport.Extent.Height - viewport.Viewport.Height);
        context.Flush();
        var lastRowTop = rowButtons[^1].TranslatePoint(default, viewport)!.Value;
        Assert.InRange(lastRowTop.Y, 0, viewport.Viewport.Height - rowButtons[^1].Bounds.Height);
    }

    [AvaloniaFact]
    public void MainWindow_NewsList_WithThreeItems_SizesViewportToContent()
    {
        using var context = CreateContext();
        ApplyRemoteState(context, state => state.OperationsResource = new OperationsResourceResponse
        {
            OperationsResourceOpen = true,
            NewsList = SingleCategoryNews("News", 3)
        });

        var viewport = context.ByClass<ScrollViewer>("news-viewport");
        var rowButtons = viewport.GetVisualDescendants().OfType<Button>().Where(c => c.Classes.Contains("news-row")).ToArray();
        Assert.Equal(3, rowButtons.Length);
        Assert.All(rowButtons, r => Assert.Equal(36, r.Bounds.Height));
        Assert.Equal(124, viewport.Viewport.Height);
        Assert.Equal(viewport.Viewport.Height, viewport.Extent.Height);
    }

    [AvaloniaFact]
    public void MainWindow_RemoteContent_WithOverflow_ScrollsOuterTransparentContainer()
    {
        using var context = CreateContext();
        ApplyRemoteState(context, state =>
        {
            state.BaseConfig = new BaseConfigResponse { NoticePopOpen = true, NoticeContent = new string('N', 500) };
            state.OperationsResource = new OperationsResourceResponse
            {
                OperationsResourceOpen = true,
                OperationsBannerList = [new OperationsBannerItem { BannerImg = "", JumpUrl = "https://news.example.invalid/banner" }],
                NewsList = SingleCategoryNews("News", 3)
            };
        });

        var layoutHost = context.ByClass<ScrollViewer>("remote-content-layout-host");
        Assert.True(layoutHost.Extent.Height > layoutHost.Viewport.Height);
    }

    [AvaloniaFact]
    public void MainWindow_NewsTabs_KeepVisualGapBetweenHeaderAndSelectedIndicator()
    {
        using var context = CreateContext();
        ApplyRemoteState(context, state => state.OperationsResource = new OperationsResourceResponse
        {
            OperationsResourceOpen = true,
            NewsList = new NewsListEnvelope
            {
                Code = 0,
                Data = new NewsListData
                {
                    News =
                    [
                        new NewsTypeItem { TypeLabel = "News", Rows = [new NewsRowItem { Title = "News item", Link = "https://news.example.invalid/1", PublishTime = 1_700_000_000_000 }] },
                        new NewsTypeItem { TypeLabel = "Events", Rows = [new NewsRowItem { Title = "Event item", Link = "https://news.example.invalid/2", PublishTime = 1_700_000_000_001 }] }
                    ]
                }
            }
        });

        var selectedTab = context.Single<TabItem>(tab => tab.IsSelected);
        var header = selectedTab.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "News");
        var indicator = selectedTab.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PART_SelectedPipe" && b.IsEffectivelyVisible);
        var gap = indicator.TranslatePoint(default, selectedTab)!.Value.Y - (header.TranslatePoint(default, selectedTab)!.Value.Y + header.Bounds.Height);
        Assert.True(gap >= 3, $"Expected at least 3 px between tab header and indicator, but measured {gap} px.");
    }

    [AvaloniaFact]
    public async Task RemoteContent_BannerImage_BindsDecodedBitmapAndReleasesItWithTheContent()
    {
        const string bannerUrl = "https://banner.example.invalid/decoded.png";
        using var context = CreateContext(configure: services =>
            services.AddSingleton<IRemoteHttpTransport>(new StubRemoteHttpTransport(_ => SolidPngBytes())));
        ApplyRemoteState(context, state => state.OperationsResource = SingleBanner(bannerUrl));

        await HeadlessTestHost.WaitUntilAsync(
            () => context.ViewModel.RemoteContent.BannerItems.Count == 1 && context.ViewModel.RemoteContent.BannerItems[0].BannerBitmap is not null,
            TimeSpan.FromSeconds(10), "The banner bitmap was never bound.");
        var bound = context.ViewModel.RemoteContent.BannerItems[0].BannerBitmap!;

        ApplyRemoteState(context);
        Assert.Empty(context.ViewModel.RemoteContent.BannerItems);
        Assert.Throws<ObjectDisposedException>(() => _ = bound.PixelSize);
    }

    [AvaloniaFact]
    public void MainWindow_SocialChip_HoverKeepsOpaqueBackgroundOverWallpaper()
    {
        using var context = CreateContext();
        ApplyRemoteState(context, state => state.SocialMediaResource = new SocialMediaResourceResponse
        {
            SocialMediaResourceOpen = true,
            SocialMediaResourceList = [new SocialMediaResourceItem { SocialMediaChannel = "Twitter", JumpUrl = "https://x.example.invalid/" }]
        });

        var chip = context.Single<Button>(c => c.Classes.Contains("social-chip") && c.Classes.Contains("official-site"));
        var chipBorder = chip.GetVisualDescendants().OfType<Border>().First();
        Assert.Equal((byte)0xFF, ((ISolidColorBrush)chipBorder.Background!).Color.A);

        var topLeft = chip.TranslatePoint(default, context.Window)!.Value;
        context.Window.MouseMove(topLeft + new Point(chip.Bounds.Width / 2, chip.Bounds.Height / 2));
        context.Flush();

        Assert.True(chip.IsPointerOver);
        Assert.Equal((byte)0xFF, Assert.IsType<SolidColorBrush>(chipBorder.Background).Color.A);
    }

    private static OperationsResourceResponse SingleBanner(string bannerUrl) => new()
    {
        OperationsResourceOpen = true,
        BannerLoop = false,
        OperationsBannerList = [new OperationsBannerItem { BannerImg = bannerUrl, JumpUrl = "" }]
    };

    private static byte[] SolidPngBytes()
    {
        using var directory = TestDirectory.Create();
        var path = Path.Combine(directory.Path, "banner.png");
        HeadlessTestHost.WriteSolidPng(path, Brushes.Orange, 64, 24);
        return File.ReadAllBytes(path);
    }
}
