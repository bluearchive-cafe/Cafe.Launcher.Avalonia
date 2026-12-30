using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Material.Icons;

namespace Cafe.Launcher.UI.Models;

internal sealed record AboutCredit(string Name, string Description, string Url, MaterialIconKind IconKind);

internal sealed record AboutBuildInfoRow(string Label, string Value);

internal static class SettingsCategoryCodes
{
    public const string General = "general";
    public const string Game = "game";
    public const string DownloadNetwork = "download-network";
    public const string Appearance = "appearance";
    public const string Advanced = "advanced";
    public const string About = "about";

    public static string Normalize(string? code) =>
        code is General or Game or DownloadNetwork or Appearance or Advanced or About
            ? code
            : General;
}

internal sealed partial class ThemeColorPaletteItem : ObservableObject
{
    [ObservableProperty]
    private int index;

    [ObservableProperty]
    private string colorHex = "";

    [ObservableProperty]
    private IBrush brush = Brushes.Transparent;

    [ObservableProperty]
    private bool isSelected;
}
