using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Metadata;
using Material.Icons;
using Material.Icons.Avalonia;

namespace Cafe.Launcher.UI.Controls;

/// <summary>
/// Reusable two-column setup wizard step stage (ADR-059): left guidance column with
/// semantic circular icon badge, title, hint, and optional extra slot; right tonal
/// <c>Border.wizard-panel</c> hosting step-specific content.
/// </summary>
internal sealed class WizardStepLayout : Grid
{
    public static readonly StyledProperty<MaterialIconKind> IconKindProperty =
        AvaloniaProperty.Register<WizardStepLayout, MaterialIconKind>(nameof(IconKind));

    public static readonly StyledProperty<bool> IsSuccessBadgeProperty =
        AvaloniaProperty.Register<WizardStepLayout, bool>(nameof(IsSuccessBadge));

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<WizardStepLayout, string?>(nameof(Title));

    public static readonly StyledProperty<string?> HintProperty =
        AvaloniaProperty.Register<WizardStepLayout, string?>(nameof(Hint));

    public static readonly StyledProperty<object?> ContextExtraProperty =
        AvaloniaProperty.Register<WizardStepLayout, object?>(nameof(ContextExtra));

    public static readonly StyledProperty<object?> PanelContentProperty =
        AvaloniaProperty.Register<WizardStepLayout, object?>(nameof(PanelContent));

    public static readonly StyledProperty<bool> IsFlushPanelProperty =
        AvaloniaProperty.Register<WizardStepLayout, bool>(nameof(IsFlushPanel));

    private readonly Border iconBadge;
    private readonly MaterialIcon icon;
    private readonly TextBlock titleText;
    private readonly TextBlock hintText;
    private readonly ContentPresenter contextExtraPresenter;
    private readonly Border rightPanel;
    private readonly ContentPresenter panelPresenter;

    public MaterialIconKind IconKind
    {
        get => GetValue(IconKindProperty);
        set => SetValue(IconKindProperty, value);
    }

    public bool IsSuccessBadge
    {
        get => GetValue(IsSuccessBadgeProperty);
        set => SetValue(IsSuccessBadgeProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Hint
    {
        get => GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }

    public object? ContextExtra
    {
        get => GetValue(ContextExtraProperty);
        set => SetValue(ContextExtraProperty, value);
    }

    [Content]
    public object? PanelContent
    {
        get => GetValue(PanelContentProperty);
        set => SetValue(PanelContentProperty, value);
    }

    public bool IsFlushPanel
    {
        get => GetValue(IsFlushPanelProperty);
        set => SetValue(IsFlushPanelProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(Grid);

    public WizardStepLayout()
    {
        Classes.Add("wizard-step");
        Classes.Add("wizard-step-layout");
        ColumnDefinitions = new ColumnDefinitions("Auto,*");
        IsVisible = false;
        RenderTransform = new TranslateTransform();

        icon = new MaterialIcon
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        icon.Classes.Add("wizard-context-glyph");

        iconBadge = new Border { Child = icon };
        iconBadge.Classes.Add("wizard-context-icon");

        titleText = new TextBlock();
        titleText.Classes.Add("wizard-step-title");

        hintText = new TextBlock();
        hintText.Classes.Add("wizard-step-hint");

        contextExtraPresenter = new ContentPresenter { IsVisible = false };

        var contextPanel = new StackPanel();
        contextPanel.Classes.Add("wizard-context");
        contextPanel.Children.Add(iconBadge);
        contextPanel.Children.Add(titleText);
        contextPanel.Children.Add(hintText);
        contextPanel.Children.Add(contextExtraPresenter);

        panelPresenter = new ContentPresenter();
        rightPanel = new Border
        {
            Child = panelPresenter,
            VerticalAlignment = VerticalAlignment.Center
        };
        rightPanel.Classes.Add("wizard-panel");
        Grid.SetColumn(rightPanel, 1);

        Children.Add(contextPanel);
        Children.Add(rightPanel);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IconKindProperty)
        {
            icon.Kind = change.GetNewValue<MaterialIconKind>();
        }
        else if (change.Property == IsSuccessBadgeProperty)
        {
            var isSuccess = change.GetNewValue<bool>();
            iconBadge.Classes.Set("success", isSuccess);
            icon.Classes.Set("success", isSuccess);
        }
        else if (change.Property == TitleProperty)
        {
            titleText.Text = change.GetNewValue<string?>();
        }
        else if (change.Property == HintProperty)
        {
            hintText.Text = change.GetNewValue<string?>();
        }
        else if (change.Property == ContextExtraProperty)
        {
            var extra = change.GetNewValue<object?>();
            contextExtraPresenter.Content = extra;
            contextExtraPresenter.IsVisible = extra is not null;
        }
        else if (change.Property == PanelContentProperty)
        {
            panelPresenter.Content = change.GetNewValue<object?>();
        }
        else if (change.Property == IsFlushPanelProperty)
        {
            var isFlush = change.GetNewValue<bool>();
            rightPanel.Classes.Set("wizard-agreement-panel", isFlush);
            rightPanel.VerticalAlignment = isFlush ? VerticalAlignment.Stretch : VerticalAlignment.Center;
        }
    }
}
