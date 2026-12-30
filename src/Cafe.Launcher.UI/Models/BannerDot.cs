using Avalonia.Media;

namespace Cafe.Launcher.UI.Models;

/// <summary>
/// 表示单个轮播图指示点。颜色由主题感知的样式类
/// （MainWindow.Styles.axaml 中的 Border.banner-dot / Border.banner-dot.active）控制。
/// </summary>
internal sealed partial class BannerDot : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public int Index { get; init; }

    private string accessibleName = "";
    public string AccessibleName
    {
        get => accessibleName;
        set => SetProperty(ref accessibleName, value);
    }

    private bool isActive;
    public bool IsActive
    {
        get => isActive;
        set => SetProperty(ref isActive, value);
    }
}
