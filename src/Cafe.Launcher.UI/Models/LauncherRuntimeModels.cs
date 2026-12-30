using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Avalonia.Media;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Constants;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cafe.Launcher.UI.Models;

/// <summary>
/// 带可观察 Code/DisplayName 属性的下拉可选项基类。
/// </summary>
public abstract class SelectableOption : ObservableObject
{
    public string Code { get; set => SetProperty(ref field, value); } = "";

    public string DisplayName { get; set => SetProperty(ref field, value); } = "";

    public string Description { get; set => SetProperty(ref field, value); } = "";

    internal LocalizationKeys? DisplayNameKey { get; init; }

    internal LocalizationKeys? DescriptionKey { get; init; }
}

internal sealed class SettingOption : SelectableOption
{
    public string IconKind { get; init; } = "CogOutline";

    public string SelectedIconKind { get; init; } = "Cog";
}

public sealed class LanguageOption : SelectableOption
{
}

/// <summary>主题色来源选项，其色点预览反映该来源当前解析出的颜色。</summary>
internal sealed class ThemeColorOption : SelectableOption
{
    public IBrush PreviewBrush { get; set => SetProperty(ref field, value); } = Brushes.Transparent;
}

internal sealed class GameOperationResult
{
    public bool Success { get; set; }

    public string Message { get; set; } = "";

    public GameOperationErrorCode ErrorCode { get; set; } = GameOperationErrorCode.None;

    public int AffectedFileCount { get; set; }

    /// <summary>
    /// 本次操作涉及的文件合计字节数。卸载执行结果是实际删除的普通文件字节数，
    /// 包含清单外资源与安装状态；确认框的目录大小另由测量结果提供。
    /// </summary>
    public long AffectedBytes { get; set; }

    public int FailedFileCount { get; set; }

    /// <summary>仅卸载设置；完整残留与保留路径供结果表面直接绑定。</summary>
    public UninstallResultDetails? UninstallDetails { get; set; }
}

internal sealed class RemoteContentItem : ObservableObject
{
    public string Title { get; set => SetProperty(ref field, value); } = "";
    public string Subtitle { get; set => SetProperty(ref field, value); } = "";
    public string Url { get; set => SetProperty(ref field, value); } = "";
    public string ImageUrl { get; set => SetProperty(ref field, value); } = "";
    public string SocialIconKind { get; set => SetProperty(ref field, value); } = "Link";
    public global::Avalonia.Media.Imaging.Bitmap? BannerBitmap { get; set => SetProperty(ref field, value); }
    public bool IsImageLoading { get; private set => SetProperty(ref field, value); } = true;
    public bool IsImageLoadFailed { get; private set => SetProperty(ref field, value); }

    public void MarkImageLoading()
    {
        IsImageLoading = true;
        IsImageLoadFailed = false;
    }

    public void MarkImageLoaded()
    {
        IsImageLoading = false;
        IsImageLoadFailed = false;
    }

    public void MarkImageLoadFailed()
    {
        IsImageLoading = false;
        IsImageLoadFailed = true;
    }
}

internal sealed class NewsCategory : ObservableObject
{
    public string Label { get; set => SetProperty(ref field, value); } = "";

    public ObservableCollection<RemoteContentItem> Items { get; } = [];
}
