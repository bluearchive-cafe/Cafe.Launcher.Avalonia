using System.Globalization;

namespace Cafe.Launcher.Tests;

/// <summary>
/// Restores the four process-wide culture slots a test may overwrite. Unlike the
/// production <c>SystemCultureSnapshot</c> (current-thread slots only), this also
/// restores the default-thread slots that <c>ApplyCulture</c> writes. Optional
/// arguments apply the requested culture (and its default-thread counterpart) up front.
/// </summary>
internal sealed class CultureScope : IDisposable
{
    private readonly CultureInfo savedCulture = CultureInfo.CurrentCulture;
    private readonly CultureInfo savedUiCulture = CultureInfo.CurrentUICulture;
    private readonly CultureInfo? savedDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
    private readonly CultureInfo? savedDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;

    public CultureScope(string? culture = null, string? uiCulture = null)
    {
        if (culture is not null) { CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = new CultureInfo(culture); }
        if (uiCulture is not null) { CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = new CultureInfo(uiCulture); }
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = savedCulture;
        CultureInfo.CurrentUICulture = savedUiCulture;
        CultureInfo.DefaultThreadCurrentCulture = savedDefaultCulture;
        CultureInfo.DefaultThreadCurrentUICulture = savedDefaultUiCulture;
    }
}
