using System;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cafe.Launcher.UI.Models;

internal enum ResourcePanelItemStatus
{
    Loading,
    Ready,
    Waiting,
    Failed
}

internal static class ResourcePanelResourceCodes
{
    public const string Text = "text";
    public const string Voice = "voice";
    public const string Media = "media";
}

internal static class ResourcePanelResourceModes
{
    public const string Chinese = "cn";
    public const string Japanese = "jp";
}

internal sealed class ResourcePanelStatusResponse
{
    [JsonPropertyName("text")]
    public ResourcePanelStatusGroup Text { get; set; } = new();

    [JsonPropertyName("voice")]
    public ResourcePanelStatusGroup Voice { get; set; } = new();

    [JsonPropertyName("media")]
    public ResourcePanelStatusGroup Media { get; set; } = new();
}

internal sealed class ResourcePanelStatusGroup
{
    [JsonPropertyName("official")]
    public ResourcePanelVersionInfo Official { get; set; } = new();

    [JsonPropertyName("localized")]
    public ResourcePanelVersionInfo Localized { get; set; } = new();
}

internal sealed class ResourcePanelVersionInfo
{
    [JsonPropertyName("version")]
    public string? Version { get; set; }
}

internal sealed class ResourcePanelConfigResponse
{
    [JsonPropertyName("text")]
    public string? Text { get; set; }

    [JsonPropertyName("voice")]
    public string? Voice { get; set; }

    [JsonPropertyName("media")]
    public string? Media { get; set; }
}

internal sealed partial class ResourcePanelItem : ObservableObject
{
    public ResourcePanelItem(string code)
    {
        Code = code;
    }

    public string Code { get; }

    [ObservableProperty]
    private string displayName = "";

    [ObservableProperty]
    private string statusText = "";

    [ObservableProperty]
    private string officialVersion = "--";

    [ObservableProperty]
    private string localizedVersion = "--";

    [ObservableProperty]
    private bool isEnabled;

    [ObservableProperty]
    private ResourcePanelItemStatus status;

    public bool IsOperable => Status is ResourcePanelItemStatus.Ready or ResourcePanelItemStatus.Waiting;

    /// <summary>
    /// 获取供视图映射到状态胶囊样式类的四个分状态展示标志。
    /// 这些属性均由 <see cref="Status"/> 派生，状态机本身只写入枚举值。
    /// </summary>
    public bool IsStatusLoading => Status == ResourcePanelItemStatus.Loading;

    public bool IsStatusReady => Status == ResourcePanelItemStatus.Ready;

    public bool IsStatusWaiting => Status == ResourcePanelItemStatus.Waiting;

    public bool IsStatusFailed => Status == ResourcePanelItemStatus.Failed;

    partial void OnStatusChanged(ResourcePanelItemStatus value)
    {
        OnPropertyChanged(nameof(IsOperable));
        OnPropertyChanged(nameof(IsStatusLoading));
        OnPropertyChanged(nameof(IsStatusReady));
        OnPropertyChanged(nameof(IsStatusWaiting));
        OnPropertyChanged(nameof(IsStatusFailed));
    }

    [ObservableProperty]
    private string statusIconKind = "";

    /// <summary>
    /// 获取官方版本与汉化版本是否具有相同的有效值，用于将两列版本对比折叠为单行显示。
    /// </summary>
    public bool IsVersionAligned =>
        !string.IsNullOrWhiteSpace(OfficialVersion)
        && OfficialVersion != "--"
        && string.Equals(OfficialVersion, LocalizedVersion, StringComparison.Ordinal);

    partial void OnOfficialVersionChanged(string value) => OnPropertyChanged(nameof(IsVersionAligned));

    partial void OnLocalizedVersionChanged(string value) => OnPropertyChanged(nameof(IsVersionAligned));
}
