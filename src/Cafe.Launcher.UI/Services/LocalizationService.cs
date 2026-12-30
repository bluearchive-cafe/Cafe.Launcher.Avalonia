using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Resources;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// 通过单一键值索引向 Avalonia 绑定提供本地化文本，将具体资源键封装在 resx 实现内部。
/// </summary>
public sealed class LocalizedTextCatalog : INotifyPropertyChanged, IDisposable
{
    private static readonly PropertyChangedEventArgs ItemIndexerChangedArgs = new("Item[]");
    private static readonly PropertyChangedEventArgs ItemPropertyChangedArgs = new("Item");
    private static readonly PropertyChangedEventArgs AllPropertiesChangedArgs = new(string.Empty);

    private readonly LocalizationService localizer;
    private bool disposed;

    public LocalizedTextCatalog(LocalizationService localizer)
    {
        this.localizer = localizer;
        localizer.LanguageChanged += OnLanguageChanged;
    }

    /// <summary>获取与资源键关联的本地化文本。</summary>
    public string this[string key] => localizer.T(Resources.LauncherResourceCatalog.Parse(key));

    public string this[LocalizationKeys key] => localizer.T(key);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        PropertyChanged?.Invoke(this, ItemIndexerChangedArgs);
        PropertyChanged?.Invoke(this, ItemPropertyChangedArgs);
        PropertyChanged?.Invoke(this, AllPropertiesChangedArgs);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        localizer.LanguageChanged -= OnLanguageChanged;
    }
}

/// <summary>资源查找或格式化无法生成 UI 文本时触发的事件载荷。</summary>
public sealed class LocalizationFailureEventArgs : EventArgs
{
    /// <summary>使用诊断异常初始化事件载荷。</summary>
    public LocalizationFailureEventArgs(Exception exception)
    {
        Exception = exception;
    }

    /// <summary>获取应记录到日志但不应原样展示给用户的异常。</summary>
    public Exception Exception { get; }
}

/// <summary>解析本地化 UI 字符串并应用当前选定的进程区域性。</summary>
public sealed class LocalizationService
{
    private readonly SystemCultureSnapshot cultureSnapshot;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly ILocalizationResourceSource resourceSource;
    private string currentAutoResolvedLanguage = LauncherLanguages.English;

    /// <summary>
    /// DI 构造函数。构造时捕获系统区域性快照并记录自动解析的语言，
    /// 以便后续手动切换语言后再切回 "auto" 时能恢复真实的启动期系统区域性。
    /// </summary>
    public LocalizationService(SystemCultureSnapshot cultureSnapshot, ILauncherDiagnostics diagnostics)
        : this(cultureSnapshot, diagnostics, new ResourceManagerLocalizationSource())
    {
    }

    internal LocalizationService(
        SystemCultureSnapshot cultureSnapshot,
        ILauncherDiagnostics diagnostics,
        ILocalizationResourceSource resourceSource)
    {
        this.cultureSnapshot = cultureSnapshot;
        this.diagnostics = diagnostics;
        this.resourceSource = resourceSource;
        CaptureStartupCulture();
    }

    /// <summary>供测试和静态工厂方法使用的无参构造函数。</summary>
    internal LocalizationService()
        : this(new SystemCultureSnapshot(), LauncherLog.CreateDetached())
    {
    }

    /// <summary>使用调用方提供的资源源构造实例，供测试使用。</summary>
    internal LocalizationService(ILocalizationResourceSource resourceSource)
        : this(new SystemCultureSnapshot(), LauncherLog.CreateDetached(), resourceSource)
    {
    }

    public string CurrentLanguage { get; private set; } = LauncherLanguages.English;

    public event EventHandler? LanguageChanged;

    /// <summary>
    /// 当资源查找或格式化失败时触发，使应用级错误处理器能够提示用户而无需暴露资源键或格式模板。
    /// </summary>
    public event EventHandler<LocalizationFailureEventArgs>? LocalizationFailure;

    public string SetLanguage(string language)
    {
        var previousLanguage = CurrentLanguage;
        if (language == LauncherLanguages.Auto)
        {
            cultureSnapshot.Restore();
            CultureInfo.DefaultThreadCurrentCulture = cultureSnapshot.Culture;
            CultureInfo.DefaultThreadCurrentUICulture = cultureSnapshot.UiCulture;
            CurrentLanguage = currentAutoResolvedLanguage;
        }
        else
        {
            CurrentLanguage = LauncherCultureResolver.ResolveEffectiveLanguage(language);
            ApplyCulture(CurrentLanguage);
        }

        if (!string.Equals(previousLanguage, CurrentLanguage, StringComparison.Ordinal))
        {
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }

        return CurrentLanguage;
    }

    /// <summary>在手动选择语言之前捕获操作系统的区域性快照。</summary>
    public void CaptureStartupCulture()
    {
        cultureSnapshot.Capture();
        currentAutoResolvedLanguage = LauncherCultureResolver.ResolveSystemLanguage(
            cultureSnapshot.UiCulture.Name);
    }

    /// <summary>按当前活动 UI 语言查找单个资源键。</summary>
    public string T(LocalizationKeys key) => Lookup(Resources.LauncherResourceCatalog.Name(key));

    /// <summary>供注入测试表使用的字符串查找入口；生产代码应使用强类型键。</summary>
    internal string Lookup(string key)
    {
        // 按 CurrentLanguage 而非调用线程的区域性解析：启动期间 SetLanguage 可能在非 UI 线程运行，
        // 若回退到线程区域性，XAML 绑定可能会按系统语言而非用户选定语言解析，导致界面混杂多语言或法律文本错位。
        var result = resourceSource.GetString(CurrentLanguage, key);
        return result ?? ReportFailure($"Missing key '{key}' for language '{CurrentLanguage}'.");
    }

    /// <summary>
    /// 在不切换当前活动 UI 语言的前提下，按指定启动器语言查找单个资源键。
    /// 迁移清理逻辑借此识别先前语言环境下写入的文本（如桌面快捷方式名称）。
    /// </summary>
    internal string? LookupForLanguage(string effectiveLanguage, LocalizationKeys key) =>
        resourceSource.GetString(effectiveLanguage, Resources.LauncherResourceCatalog.Name(key));

    /// <summary>按当前活动区域性查找并格式化资源键。</summary>
    public string F(LocalizationKeys key, params object?[] args) => Format(Resources.LauncherResourceCatalog.Name(key), args);

    internal string Format(string key, params object?[] args)
    {
        var template = Lookup(key);
        try
        {
            return string.Format(
                LauncherCultureResolver.GetCultureFor(CurrentLanguage), template, args);
        }
        catch (FormatException)
        {
            return ReportFailure($"Format exception for key '{key}'.");
        }
    }

    public static IReadOnlyList<LanguageOption> GetLanguageOptions(LocalizationService localizer) =>
    [
        new LanguageOption { Code = LauncherLanguages.Auto, DisplayName = localizer.T(LocalizationKeys.LanguageAuto) },
        new LanguageOption { Code = LauncherLanguages.English, DisplayName = "English" },
        new LanguageOption { Code = LauncherLanguages.SimplifiedChinese, DisplayName = "简体中文" },
        new LanguageOption { Code = LauncherLanguages.TraditionalChinese, DisplayName = "繁體中文" },
        new LanguageOption { Code = LauncherLanguages.Japanese, DisplayName = "日本語" }
    ];

    private void ApplyCulture(string effectiveLanguage)
    {
        var culture = LauncherCultureResolver.GetCultureFor(effectiveLanguage);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    private string ReportFailure(string message)
    {
        var exception = new MissingManifestResourceException(message);
        var failureHandler = LocalizationFailure;
        if (failureHandler is null)
        {
            _ = diagnostics.ErrorAsync("Localization", exception);
        }
        else
        {
            failureHandler(this, new LocalizationFailureEventArgs(exception));
        }

        return "Localization unavailable.";
    }
}
