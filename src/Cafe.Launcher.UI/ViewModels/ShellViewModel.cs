using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Features.ResourcePanel;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Helpers;
using Material.Icons;

namespace Cafe.Launcher.UI.ViewModels;

internal partial class ShellViewModel : ObservableObject, IDisposable
{
    private readonly LocalizationService localizer;
    private readonly ToastService toastService;
    private readonly PresentationEnvironment environment;
    private readonly string defaultProductName;
    private readonly LauncherBuildIdentity? buildIdentity;
    private readonly string cafeWebsiteUrl;
    private readonly CancellationTokenSource lifetimeCts = new();
    // 令牌在构造时取出：Dispose 之后在途跨日监控仍可能读到它，避免访问已释放 CTS 抛 ObjectDisposedException。
    private readonly CancellationToken lifetimeToken;
    private int dateWatchStarted;
    private int decemberEighthTapCount;
    private DateTime? lastDecemberEighthTapAt;
    private volatile bool disposed;

    internal const int DecemberEighthEasterEggRequiredTaps = 5;
    internal static readonly TimeSpan DecemberEighthEasterEggTapWindow = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan MinimumDateWatchDelay = TimeSpan.FromMilliseconds(100);

    private static readonly string RuntimeDescription =
        $"{RuntimeInformation.FrameworkDescription} ({RuntimeInformation.RuntimeIdentifier})";
    private static readonly string PlatformDescription =
        $"{RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})";

    [ObservableProperty]
    private string productName = "";

    /// <summary>当前本地日期是否为 12 月 8 日；随启动判定与运行期跨日复核动态更新，供关于页与内置默认背景共用。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTriggerDecemberEighthEasterEgg))]
    private bool isDecemberEighthEasterEggActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTriggerDecemberEighthEasterEgg))]
    private bool hasTriggeredDecemberEighthEasterEgg;

    /// <summary>12 月 8 日且本次进入尚未触发彩蛋提示时，关于页产品名可交互；触发一次或非 12 月 8 日时呈现为静态文字。</summary>
    public bool CanTriggerDecemberEighthEasterEgg =>
        IsDecemberEighthEasterEggActive && !HasTriggeredDecemberEighthEasterEgg;

    [ObservableProperty]
    private string launcherVersionText = "";

    /// <summary>Title-bar label with an invariant v prefix and the host's complete version.</summary>
    public string TitleBarVersionText => buildIdentity?.LauncherVersion is { Length: > 0 } version
        ? $"v{version}"
        : "";

    [ObservableProperty]
    private string frameworkVersionText = "";

    [ObservableProperty]
    private string avaloniaVersionText = "";

    /// <summary>Whether the host platform is Linux; gates Linux-only settings such as the game runtime.</summary>
    public bool IsLinuxPlatform => OperatingSystem.IsLinux();

    // 关于分区（ADR-018 融合变体）：身份卡版本 caption 与 key-value 行的值。
    [ObservableProperty]
    private string versionCaptionText = "";

    [ObservableProperty]
    private string commitShaValue = "";

    [ObservableProperty]
    private string buildConfigValue = "";

    [ObservableProperty]
    private string platformValue = "";

    [ObservableProperty]
    private string pathText = "";

    [ObservableProperty]
    private string versionText = "";

    [ObservableProperty]
    private string networkText = "";

    [ObservableProperty]
    private string downloadSourceText = "";

    [ObservableProperty]
    private string launchCheckText = "";

    [ObservableProperty]
    private string executableText = "";

    [ObservableProperty]
    private string executableNameText = "";

    [ObservableProperty]
    private string launchCheckValueText = "";

    [ObservableProperty]
    private string diskSpaceText = "";

    [ObservableProperty]
    private bool isInstallBlockedByDiskSpace;

    [ObservableProperty]
    private string installDiskSpaceMessage = "";

    [ObservableProperty]
    private string settingsSummary = "";

    [ObservableProperty]
    private bool isBusy = true;

    [ObservableProperty]
    private FontFamily fontFamily =
        LanguageFontFamilyService.GetForEffectiveLanguage(LauncherLanguages.English);

    public LocalizedTextCatalog I18n { get; }

    [ObservableProperty]
    private IReadOnlyList<AboutCredit> contributors = [];

    [ObservableProperty]
    private IReadOnlyList<AboutCredit> specialThanks = [];

    /// <param name="productProfile">
    /// 产品档案：窗口标题、托盘与关于页展示的产品名来自它。
    /// </param>
    /// <param name="buildIdentity">
    /// 宿主注入的构建标识（版本/提交/构建时间/配置）。此前读宿主 <c>BuildInfo</c>，迁入 UI 后改为注入。
    /// </param>
    public ShellViewModel(
        LauncherProductProfile productProfile,
        LocalizationService localizer,
        ToastService toastService,
        PresentationEnvironment environment,
        LauncherBuildIdentity? buildIdentity = null)
    {
        this.localizer = localizer;
        this.toastService = toastService;
        this.environment = environment;
        defaultProductName = productProfile.ProductName;
        this.buildIdentity = buildIdentity;
        cafeWebsiteUrl = productProfile.CafeWebsiteUrl;
        lifetimeToken = lifetimeCts.Token;
        var startupDate = environment.GetLocalNow();
        isDecemberEighthEasterEggActive = IsDecemberEighth(startupDate);
        productName = ResolveProductName(defaultProductName, startupDate, Random.Shared.Next(2));
        I18n = new LocalizedTextCatalog(localizer);
        RefreshAboutCredits();
    }

    /// <summary>
    /// 启动指向下一个本地零点的单次定时等待循环（幂等，只启动一次）；
    /// 跨 12/7→12/8 或 12/8→12/9 时在 UI 线程同步刷新彩蛋状态。
    /// </summary>
    public void StartDecemberEighthDateWatch(CancellationToken cancellationToken, Action<Exception>? onError = null)
    {
        if (disposed || Interlocked.CompareExchange(ref dateWatchStarted, 1, 0) != 0)
        {
            return;
        }

        _ = RunDecemberEighthDateWatchAsync(onError, cancellationToken);
    }

    /// <summary>复核当前本地日期并按需进入或退出 12 月 8 日彩蛋；同日复核幂等无副作用。</summary>
    public void RefreshDecemberEighthEasterEggDate()
    {
        if (disposed)
        {
            return;
        }

        RefreshDecemberEighthEasterEggDate(environment.GetLocalNow());
    }

    private void RefreshDecemberEighthEasterEggDate(DateTime currentLocalTime)
    {
        var shouldBeActive = IsDecemberEighth(currentLocalTime);
        if (shouldBeActive == IsDecemberEighthEasterEggActive)
        {
            return;
        }

        ResetDecemberEighthTapState();
        ProductName = ResolveProductName(defaultProductName, currentLocalTime, Random.Shared.Next(2));
        if (shouldBeActive)
        {
            // 先复位已触发标志再激活，保证进入彩蛋期时 CanTriggerDecemberEighthEasterEgg 一次到位。
            HasTriggeredDecemberEighthEasterEgg = false;
            IsDecemberEighthEasterEggActive = true;
        }
        else
        {
            // 先关闭彩蛋标志再复位已触发标志，避免 CanTriggerDecemberEighthEasterEgg 闪过 false→true→false。
            IsDecemberEighthEasterEggActive = false;
            HasTriggeredDecemberEighthEasterEgg = false;
        }
    }

    private async Task RunDecemberEighthDateWatchAsync(Action<Exception>? onError, CancellationToken cancellationToken)
    {
        try
        {
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                lifetimeToken);
            var token = linkedCts.Token;

            while (!token.IsCancellationRequested && !disposed)
            {
                var delay = CalculateDelayUntilNextLocalMidnight(environment.GetLocalNow());
                await environment.DelayUntilDateCheckAsync(delay, token);
                token.ThrowIfCancellationRequested();
                if (disposed)
                {
                    return;
                }

                await environment.InvokeOnUiAsync(RefreshDecemberEighthEasterEggDate);
            }
        }
        catch (OperationCanceledException)
        {
            // 宿主关闭、释放或 UI 调度器退场取消了零点等待或派发。
        }
        catch (ObjectDisposedException) when (disposed)
        {
            // Disposed concurrently while cancelling.
        }
        catch (Exception ex)
        {
            onError?.Invoke(ex);
        }
    }

    [RelayCommand]
    private void ShowDecemberEighthEasterEgg()
    {
        if (disposed || !CanTriggerDecemberEighthEasterEgg)
        {
            return;
        }

        var now = environment.GetLocalNow();
        if (!IsDecemberEighth(now))
        {
            RefreshDecemberEighthEasterEggDate(now);
            return;
        }

        if (lastDecemberEighthTapAt is { } previous
            && now >= previous
            && now - previous <= DecemberEighthEasterEggTapWindow)
        {
            decemberEighthTapCount++;
        }
        else
        {
            decemberEighthTapCount = 1;
        }

        lastDecemberEighthTapAt = now;
        if (decemberEighthTapCount < DecemberEighthEasterEggRequiredTaps)
        {
            return;
        }

        ResetDecemberEighthTapState();
        HasTriggeredDecemberEighthEasterEgg = true;
        toastService.Show(localizer.T(LocalizationKeys.AboutDecemberEighthEasterEgg));
    }

    private void ResetDecemberEighthTapState()
    {
        decemberEighthTapCount = 0;
        lastDecemberEighthTapAt = null;
    }

    /// <summary>
    /// 判定给定本地日期是否处于 12 月 8 日彩蛋生效期：
    /// 常规年份严格为每年 12 月 8 日；2026 年作为 v1.6.0 首发宽限期延长至 12 月 10 日（含）。
    /// </summary>
    internal static bool IsDecemberEighth(DateTime date) =>
        date is { Month: 12, Day: 8 }
        || date is { Year: 2026, Month: 12, Day: >= 8 and <= 10 };

    /// <summary>计算距离下一个本地零点的等待时长；本地时间会折算夏令时偏移并钳制最短等待，避免临界抖动空转。</summary>
    internal static TimeSpan CalculateDelayUntilNextLocalMidnight(DateTime localNow)
    {
        if (localNow.Date >= DateTime.MaxValue.Date)
        {
            return TimeSpan.FromDays(1);
        }

        var nextMidnight = localNow.Date.AddDays(1);
        TimeSpan delay;
        if (localNow.Kind == DateTimeKind.Local)
        {
            // ToUniversalTime 会保留 DateTime.Now 内置的 DST 回拨歧义位，比直接查 GetUtcOffset(localNow) 更准确。
            var nowUtc = localNow.ToUniversalTime();
            var nextMidnightUtc = DateTime.SpecifyKind(
                nextMidnight - TimeZoneInfo.Local.GetUtcOffset(nextMidnight),
                DateTimeKind.Utc);
            delay = nextMidnightUtc - nowUtc;
        }
        else
        {
            delay = nextMidnight - localNow;
        }

        return delay >= MinimumDateWatchDelay ? delay : MinimumDateWatchDelay;
    }

    internal static string ResolveProductName(string productName, DateTime date, int randomIndex)
    {
        if (!IsDecemberEighth(date))
        {
            return productName;
        }

        return randomIndex switch
        {
            0 => "Midori Launcher",
            1 => "Momoi Launcher",
            _ => throw new ArgumentOutOfRangeException(nameof(randomIndex)),
        };
    }

    /// <summary>
    /// 语言变化时随 Shell 一并刷新的呈现成员（D10）：由 ShellLifecycle 装配后注入，
    /// 与设置页的预览委托同一「父装配后接线」惯例。
    /// 为 null 时（直构 ShellViewModel 的单元测试）只刷新 Shell 自己。
    /// </summary>
    public IReadOnlyList<ILanguageAwarePresentation>? LanguageAwarePresentations { get; set; }

    public void ApplyLanguage(
        string language,
        bool hasSnapshot)
    {
        var previousLanguage = localizer.CurrentLanguage;
        var effectiveLanguage = localizer.SetLanguage(language);
        if (effectiveLanguage != previousLanguage)
        {
            RefreshAboutCredits();
        }

        FontFamily = LanguageFontFamilyService.GetForEffectiveLanguage(effectiveLanguage);
        LauncherVersionText = localizer.F(LocalizationKeys.LauncherVersionLabel, buildIdentity?.LauncherVersion ?? "");
        FrameworkVersionText = RuntimeDescription;
        AvaloniaVersionText = ResolveAvaloniaVersion();
        var launcherVersion = buildIdentity?.LauncherVersion ?? "";
        var buildTime = buildIdentity?.BuildTime ?? "";
        VersionCaptionText = string.IsNullOrWhiteSpace(buildTime)
            ? localizer.F(LocalizationKeys.LauncherVersionLabel, launcherVersion)
            : localizer.F(LocalizationKeys.AboutVersionCaption, launcherVersion, buildTime);
        CommitShaValue = buildIdentity?.CommitSha ?? "";
        BuildConfigValue = buildIdentity?.BuildConfiguration ?? "";
        PlatformValue = PlatformDescription;

        // 展示刷新不写设置草稿：首次向导的语言预览也走这里，预览改了草稿就等于用户
        // 没保存过也把编辑器变脏（保存按钮亮起、设置页显示预览过的语言）。语言进入
        // 已保存设置只有两条路——设置页自己保存，或向导完成时整份替换。
        DiskSpaceText = localizer.T(LocalizationKeys.DiskSpaceEmpty);

        if (LanguageAwarePresentations is not null)
        {
            foreach (var presentation in LanguageAwarePresentations)
            {
                presentation.RefreshLocalizedText();
            }
        }

        if (!hasSnapshot)
        {
            SetLoadingPlaceholders();
            VersionText = localizer.T(LocalizationKeys.VersionLoading);
            NetworkText = localizer.T(LocalizationKeys.NetworkLoading);
            DownloadSourceText = localizer.T(LocalizationKeys.DownloadSourceLoading);
            LaunchCheckText = localizer.T(LocalizationKeys.LaunchCheckLoading);
            SettingsSummary = localizer.T(LocalizationKeys.Settings);
        }
    }

    public void SetLoading()
    {
        ExecutableNameText = localizer.T(LocalizationKeys.LauncherLoadingValue);
        LaunchCheckValueText = localizer.T(LocalizationKeys.LauncherLoadingValue);
    }

    /// <summary>
    /// 把四行「还在读」的占位文案复位：语言切换（尚无快照时）与刷新失败都要重写这几行，
    /// 此前逐处各抄一遍——新增一行状态就得记得改三处。
    /// </summary>
    private void SetLoadingPlaceholders()
    {
        PathText = localizer.T(LocalizationKeys.PathLoading);
        ExecutableText = localizer.T(LocalizationKeys.ExecutableLoading);
        ExecutableNameText = localizer.T(LocalizationKeys.LauncherLoadingValue);
        LaunchCheckValueText = localizer.T(LocalizationKeys.LauncherLoadingValue);
    }

    private void RefreshAboutCredits()
    {
        Contributors =
        [
            new("gytxtx", localizer.T(LocalizationKeys.AboutCreditGytxtx),
                "https://github.com/gytxtx", MaterialIconKind.AccountOutline),
            new("MF-Dust", localizer.T(LocalizationKeys.AboutCreditMfDust),
                "https://github.com/MF-Dust", MaterialIconKind.AccountOutline)
        ];
        SpecialThanks =
        [
            new("Avalonia", localizer.T(LocalizationKeys.AboutCreditAvalonia),
                "https://github.com/AvaloniaUI/Avalonia", MaterialIconKind.CodeTags),
            new("CommunityToolkit.Mvvm", localizer.T(LocalizationKeys.AboutCreditCommunityToolkit),
                "https://github.com/CommunityToolkit/dotnet", MaterialIconKind.CodeTags),
            new("Material.Icons.Avalonia", localizer.T(LocalizationKeys.AboutCreditMaterialIcons),
                "https://github.com/AvaloniaUtils/Material.Icons.Avalonia/", MaterialIconKind.CodeTags),
            new(localizer.T(LocalizationKeys.AboutCreditBlueArchiveCafe), localizer.T(LocalizationKeys.AboutCreditBlueArchiveCafeDescription),
                cafeWebsiteUrl, MaterialIconKind.CoffeeOutline),
            new(localizer.T(LocalizationKeys.AboutCreditAppIcon), localizer.T(LocalizationKeys.AboutCreditAppIconDescription),
                "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/commit/3401794c9b06956a09a6308dfaae21341b3814f5", MaterialIconKind.HeartOutline)
        ];
    }

    public void SetRefreshError(Exception exception, SettingsViewModel settings)
    {
        // 刷新失败在状态栏只报中性可行动的状态（与快照的远端不可用同措辞）；
        // 异常原文已进诊断日志，不放进行内小空间。
        NetworkText = localizer.T(LocalizationKeys.GameRemoteStateUnavailable);
        VersionText = localizer.T(LocalizationKeys.VersionUnavailable);
        // 下载源是本地配置而非远端状态，远端不可用时也照常展示已保存的选择。
        DownloadSourceText = localizer.F(
            LocalizationKeys.DownloadSourceValue,
            settings.Options.ResolveDownloadSourceDisplayName(settings.Editor.GetSavedSnapshot().PatchUrlGroup));
        SetLoadingPlaceholders();
    }

    public void ApplySnapshot(LauncherStatusSnapshot snapshot, SettingsViewModel settings)
    {
        var gameConfig = snapshot.Remote.GameConfig;
        var localGame = snapshot.LocalGame;
        var localConfig = localGame.GameConfig;

        PathText = snapshot.Settings.GamePath;
        VersionText = snapshot.RuntimeState != LauncherRuntimeState.NotInstalled
            ? localizer.F(LocalizationKeys.VersionInstalled, localConfig?.Version, gameConfig?.GameLatestVersion ?? localizer.T(LocalizationKeys.Unknown))
            : localizer.F(LocalizationKeys.VersionLatest, gameConfig?.GameLatestVersion ?? localizer.T(LocalizationKeys.Unknown));
        var networkStatus = snapshot.RuntimeState == LauncherRuntimeState.RemoteUnavailable
            ? localizer.T(LocalizationKeys.GameRemoteStateUnavailable)
            : localizer.T(LocalizationKeys.StatusNetworkLoaded);
        NetworkText = networkStatus;
        DownloadSourceText = localizer.F(
            LocalizationKeys.DownloadSourceValue,
            settings.Options.ResolveDownloadSourceDisplayName(snapshot.Settings.PatchUrlGroup));
        var launchCheckValue = settings.Options.ResolveLaunchCheckDisplayName(snapshot.Settings.LaunchCheckMode);
        SetLaunchCheckResult(launchCheckValue);
        var executableName = string.IsNullOrWhiteSpace(localConfig?.Name)
            ? gameConfig?.GameStartExeName ?? localizer.T(LocalizationKeys.Unknown)
            : localConfig.Name;
        ExecutableText = localizer.F(LocalizationKeys.ExecutableValue, executableName);
        ExecutableNameText = localizer.F(LocalizationKeys.ExecutableNameValue, executableName);
        var diskCheck = settings.Options.ResolveDiskSpaceCheck(localGame.GamePath, gameConfig?.DecompressionSize);
        DiskSpaceText = settings.Options.ResolveDiskSpaceText(gameConfig?.DecompressionSize, diskCheck);
        IsInstallBlockedByDiskSpace = snapshot.RuntimeState == LauncherRuntimeState.NotInstalled
            && diskCheck.RequiredBytes > 0
            && diskCheck.IsAvailableKnown
            && !diskCheck.HasEnoughSpace;
        InstallDiskSpaceMessage = IsInstallBlockedByDiskSpace
            ? localizer.F(
                LocalizationKeys.DiskSpaceInsufficientDetail,
                FileSizeFormatter.Format(diskCheck.RequiredBytes),
                FileSizeFormatter.Format(diskCheck.AvailableBytes!.Value))
            : "";
        SettingsSummary = localizer.F(
            LocalizationKeys.SettingsSummaryWithTheme,
            snapshot.Settings.ProxyMode,
            snapshot.Settings.CloseBehavior,
            settings.Options.ResolveLanguageDisplayName(snapshot.Settings.Language),
            settings.Options.ResolveThemeDisplayName(snapshot.Settings.ThemeMode));
    }

    public void SetLaunchCheckResult(string value)
    {
        LaunchCheckText = localizer.F(LocalizationKeys.LaunchCheckWithMessage, value);
        LaunchCheckValueText = value;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        lifetimeCts.Cancel();
        lifetimeCts.Dispose();
        I18n.Dispose();
    }

    /// <summary>Avalonia 框架版本：UI 程序集自己就能读到，不再经宿主 BuildInfo 转手。</summary>
    private static string ResolveAvaloniaVersion()
    {
        try
        {
            var version = typeof(global::Avalonia.Application).Assembly.GetName().Version;
            return version is not null ? $"{version.Major}.{version.Minor}.{version.Build}" : "0.0.0";
        }
        catch
        {
            return "0.0.0";
        }
    }
}
