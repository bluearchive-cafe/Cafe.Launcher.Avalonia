using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Cafe.Launcher.UI.Models;
using Material.Icons;
using Material.Icons.Avalonia;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// 页内状态与操作。由对应功能在问题解决时清除。
/// </summary>
internal sealed class InlineMessage : Border
{
    public static readonly StyledProperty<MessageSeverity> SeverityProperty =
        AvaloniaProperty.Register<InlineMessage, MessageSeverity>(nameof(Severity));

    public static readonly StyledProperty<MaterialIconKind?> IconKindProperty =
        AvaloniaProperty.Register<InlineMessage, MaterialIconKind?>(nameof(IconKind));

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<InlineMessage, string?>(nameof(Title));

    public static readonly StyledProperty<string?> MessageProperty =
        AvaloniaProperty.Register<InlineMessage, string?>(nameof(Message));

    public static readonly StyledProperty<Control?> ActionsProperty =
        AvaloniaProperty.Register<InlineMessage, Control?>(nameof(Actions));

    /// <summary>滚动表单提交后露出结果；不抢焦点，也不在用户继续滚动时反复定位。</summary>
    public bool RevealOnShow { get; set; }

    public Control? Actions
    {
        get => GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }

    private readonly StackPanel copyPanel = new() { VerticalAlignment = VerticalAlignment.Center };

    private readonly MaterialIcon icon;
    private readonly TextBlock titleText;
    private readonly TextBlock messageText;

    public MessageSeverity Severity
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

    public InlineMessage()
    {
        Classes.Add("inline-message");

        icon = new MaterialIcon();
        icon.Classes.Add("inline-message-icon");

        titleText = new TextBlock { IsVisible = false };
        titleText.Classes.Add("inline-message-title");

        messageText = new TextBlock { IsVisible = false };
        messageText.Classes.Add("inline-message-message");

        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
        copyPanel.Classes.Add("inline-message-copy");
        copyPanel.Children.Add(titleText);
        copyPanel.Children.Add(messageText);
        Grid.SetColumn(copyPanel, 1);

        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        layout.Classes.Add("inline-message-layout");
        layout.Children.Add(icon);
        layout.Children.Add(copyPanel);

        Child = layout;
        ApplySeverityVisuals();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsVisibleProperty && change.GetNewValue<bool>() && RevealOnShow)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (IsEffectivelyVisible) this.BringIntoView();
            }, DispatcherPriority.Loaded);
        }
        else if (change.Property == ActionsProperty)
        {
            if (change.GetOldValue<Control?>() is { } old) copyPanel.Children.Remove(old);
            if (Actions is { } actions) copyPanel.Children.Add(actions);
        }
        else if (change.Property == SeverityProperty || change.Property == IconKindProperty)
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
        Classes.Set("info", Severity == MessageSeverity.Info);
        Classes.Set("success", Severity == MessageSeverity.Success);
        Classes.Set("warning", Severity == MessageSeverity.Warning);
        Classes.Set("danger", Severity == MessageSeverity.Error);

        icon.Kind = IconKind ?? Severity switch
        {
            MessageSeverity.Warning => MaterialIconKind.AlertOutline,
            MessageSeverity.Success => MaterialIconKind.CheckCircleOutline,
            MessageSeverity.Error => MaterialIconKind.AlertCircleOutline,
            _ => MaterialIconKind.InformationOutline
        };
    }
}
