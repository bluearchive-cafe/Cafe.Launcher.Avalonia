using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Material.Icons;
using Material.Icons.Avalonia;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// Semantic severity for <see cref="InlineBanner"/>.
/// </summary>
internal enum InlineBannerSeverity
{
    Neutral,
    Info,
    Warning,
    Danger
}

/// <summary>
/// Unified M3 inline status/alert banner with leading icon, optional bold title, and wrapping message.
/// Replaces the previously separate <c>dialog-alert</c>, <c>info-strip</c>, and <c>settings-inline-banner</c> patterns.
/// </summary>
internal sealed class InlineBanner : Border
{
    public static readonly StyledProperty<InlineBannerSeverity> SeverityProperty =
        AvaloniaProperty.Register<InlineBanner, InlineBannerSeverity>(nameof(Severity));

    public static readonly StyledProperty<MaterialIconKind?> IconKindProperty =
        AvaloniaProperty.Register<InlineBanner, MaterialIconKind?>(nameof(IconKind));

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<InlineBanner, string?>(nameof(Title));

    public static readonly StyledProperty<string?> MessageProperty =
        AvaloniaProperty.Register<InlineBanner, string?>(nameof(Message));

    private readonly MaterialIcon icon;
    private readonly TextBlock titleText;
    private readonly TextBlock messageText;

    public InlineBannerSeverity Severity
    {
        get => GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    public MaterialIconKind? IconKind
    {
        get => GetValue(IconKindProperty);
        set => SetValue(IconKindProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Message
    {
        get => GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(Border);

    public InlineBanner()
    {
        Classes.Add("inline-banner");

        icon = new MaterialIcon();
        icon.Classes.Add("inline-banner-icon");

        titleText = new TextBlock { IsVisible = false };
        titleText.Classes.Add("inline-banner-title");

        messageText = new TextBlock { IsVisible = false };
        messageText.Classes.Add("inline-banner-message");

        var copyPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        copyPanel.Classes.Add("inline-banner-copy");
        copyPanel.Children.Add(titleText);
        copyPanel.Children.Add(messageText);
        Grid.SetColumn(copyPanel, 1);

        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        layout.Classes.Add("inline-banner-layout");
        layout.Children.Add(icon);
        layout.Children.Add(copyPanel);

        Child = layout;
        ApplySeverityVisuals();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == SeverityProperty || change.Property == IconKindProperty)
        {
            ApplySeverityVisuals();
        }
        else if (change.Property == TitleProperty)
        {
            var value = change.GetNewValue<string?>();
            titleText.Text = value;
            titleText.IsVisible = !string.IsNullOrEmpty(value);
        }
        else if (change.Property == MessageProperty)
        {
            var value = change.GetNewValue<string?>();
            messageText.Text = value;
            messageText.IsVisible = !string.IsNullOrEmpty(value);
        }
    }

    private void ApplySeverityVisuals()
    {
        Classes.Set("info", Severity == InlineBannerSeverity.Info);
        Classes.Set("warning", Severity == InlineBannerSeverity.Warning);
        Classes.Set("danger", Severity == InlineBannerSeverity.Danger);

        icon.Kind = IconKind ?? Severity switch
        {
            InlineBannerSeverity.Warning => MaterialIconKind.AlertOutline,
            InlineBannerSeverity.Danger => MaterialIconKind.AlertCircleOutline,
            _ => MaterialIconKind.InformationOutline
        };
    }
}
