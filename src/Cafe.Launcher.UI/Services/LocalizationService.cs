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
/// Presents localized strings to Avalonia bindings through a single key lookup.
/// The indexer is the interface: resource keys stay in the resx implementation.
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

    /// <summary>Gets the localized text associated with a resource key.</summary>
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

/// <summary>Payload raised when a resource lookup or format operation cannot produce UI text.</summary>
public sealed class LocalizationFailureEventArgs : EventArgs
{
    /// <summary>Initializes the payload with the diagnostic exception.</summary>
    public LocalizationFailureEventArgs(Exception exception)
    {
        Exception = exception;
    }

    /// <summary>Gets the failure that should be logged without being displayed verbatim.</summary>
    public Exception Exception { get; }
}

/// <summary>Resolves localized UI strings and applies the selected process culture.</summary>
public sealed class LocalizationService
{
    private readonly SystemCultureSnapshot cultureSnapshot;
    private readonly ILauncherDiagnostics diagnostics;
    private readonly ILocalizationResourceSource resourceSource;
    private string currentAutoResolvedLanguage = LauncherLanguages.English;

    /// <summary>
    /// DI constructor. Captures the OS culture snapshot and records the
    /// auto-resolved language at construction time so "auto" can restore the
    /// genuine startup culture even after a manual language selection.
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

    /// <summary>Parameterless constructor for tests and static factory methods.</summary>
    internal LocalizationService()
        : this(new SystemCultureSnapshot(), LauncherLog.CreateDetached())
    {
    }

    /// <summary>Builds a service over a caller-supplied table for tests.</summary>
    internal LocalizationService(ILocalizationResourceSource resourceSource)
        : this(new SystemCultureSnapshot(), LauncherLog.CreateDetached(), resourceSource)
    {
    }

    public string CurrentLanguage { get; private set; } = LauncherLanguages.English;

    public event EventHandler? LanguageChanged;

    /// <summary>
    /// Raised for a resource lookup or format failure so the application-level error
    /// handler can inform the user without exposing a resource key or format template.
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

    /// <summary>Captures the OS culture snapshot before manual language selection.</summary>
    public void CaptureStartupCulture()
    {
        cultureSnapshot.Capture();
        currentAutoResolvedLanguage = LauncherCultureResolver.ResolveSystemLanguage(
            cultureSnapshot.UiCulture.Name);
    }

    /// <summary>Looks up a single resource key in the active UI culture.</summary>
    public string T(LocalizationKeys key) => Lookup(Resources.LauncherResourceCatalog.Name(key));

    /// <summary>String adapter for injected test tables; production callers use typed keys.</summary>
    internal string Lookup(string key)
    {
        // Resolve by CurrentLanguage, not the calling thread's culture: SetLanguage may
        // run off the UI thread during startup, and thread-culture fallback would then
        // resolve XAML catalog bindings against the OS culture instead of the selected
        // language (mixed-language UI, legal text resolving to the wrong locale).
        var result = resourceSource.GetString(CurrentLanguage, key);
        return result ?? ReportFailure($"Missing key '{key}' for language '{CurrentLanguage}'.");
    }

    /// <summary>
    /// Looks up one key in a specific launcher language without switching the active UI
    /// language. Migration cleanup uses it to recognise text written under a previously
    /// selected language (desktop shortcut names, AUD-GAME-002).
    /// </summary>
    internal string? LookupForLanguage(string effectiveLanguage, LocalizationKeys key) =>
        resourceSource.GetString(effectiveLanguage, Resources.LauncherResourceCatalog.Name(key));

    /// <summary>Looks up and formats a resource key using the active culture.</summary>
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
