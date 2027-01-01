namespace Cafe.Launcher.Tests;

public sealed class DialogActionButtonContractTests
{
    [Fact]
    public void DialogActionStyle_UsesUnifiedMetrics()
    {
        var document = XDocument.Load(TestRepository.FromPresentationRoot("Views/Styles/Buttons.axaml"));
        var setters = GetStyleSetters(document, "Button.dialog-action");

        Assert.Equal(
            "{StaticResource Launcher.Control.Height.Dialog}",
            setters["MinHeight"]);
        Assert.Equal("{StaticResource Launcher.Component.Dialog.Action.MinWidth}", setters["MinWidth"]);
        Assert.Equal("{StaticResource Launcher.Spacing.Thickness.Horizontal.Lg}", setters["Padding"]);
        Assert.Equal(
            "{StaticResource Launcher.Typography.FontSize.Body.Md}",
            setters["FontSize"]);
        Assert.DoesNotContain("FontWeight", setters);
        var icon = GetStyleSetters(document, "materialIcons|MaterialIcon.icon-label-icon");
        Assert.Equal("{StaticResource Launcher.Icon.Md}", icon["Width"]);
        Assert.Equal(icon["Width"], icon["Height"]);
        Assert.Equal("{StaticResource Launcher.Spacing.Sm}", GetStyleSetters(document, "StackPanel.button-content")["Spacing"]);
        Assert.DoesNotContain(
            document.Descendants(),
            element =>
                element.Name.LocalName == "Style"
                && element.Attribute("Selector")?.Value == "Button.settings-footer-action");
    }

    [Fact]
    public void DialogActionStyle_FollowsBaseSemanticActionStyles()
    {
        var document = XDocument.Load(TestRepository.FromPresentationRoot("Views/Styles/Buttons.axaml"));
        var styles = document
            .Descendants()
            .Where(element => element.Name.LocalName == "Style")
            .ToList();
        var dialogActionIndex = FindStyleIndex(styles, "Button.dialog-action");

        Assert.True(
            dialogActionIndex > FindStyleIndex(styles, "Button.primary-action"),
            "Button.dialog-action must follow Button.primary-action.");
        Assert.True(
            dialogActionIndex > FindStyleIndex(styles, "Button.flat-action"),
            "Button.dialog-action must follow Button.flat-action.");
        Assert.True(
            dialogActionIndex > FindStyleIndex(styles, "Button.danger-action"),
            "Button.dialog-action must follow Button.danger-action.");
    }

    [Fact]
    public void SettingsFooterActions_UseDialogActionClass()
    {
        var settingsDocument = XDocument.Load(TestRepository.FromPresentationRoot("Views/MainWindowSettingsOverlay.axaml"));
        var settingsButtons = settingsDocument
            .Descendants()
            .Where(element =>
                element.Name.LocalName == "Button"
                && HasAnyClass(element, "flat-action", "primary-action")
                && (element.Attribute("Command")?.Value
                    is "{Binding WindowChrome.ToggleSettingsCommand}"
                    or "{Binding Settings.SaveSettingsCommand}"))
            .ToArray();

        Assert.Equal(2, settingsButtons.Length);
        Assert.Equal("primary-action dialog-action", settingsButtons[0].Attribute("Classes")?.Value);
        Assert.Equal("flat-action dialog-action", settingsButtons[1].Attribute("Classes")?.Value);
    }

    [Fact]
    public void DialogActionButtons_UseUnifiedClassAndIconSize()
    {
        var documents = new[]
        {
            XDocument.Load(TestRepository.FromPresentationRoot("Views/MainWindowDialogsOverlay.axaml")),
            XDocument.Load(TestRepository.FromPresentationRoot("Views/ResourcePanelOverlay.axaml")),
            XDocument.Load(TestRepository.FromPresentationRoot("Views/MainWindowLogViewerOverlay.axaml")),
            XDocument.Load(TestRepository.FromPresentationRoot("Views/MainWindowLogExportOverlay.axaml")),
            XDocument.Load(TestRepository.FromPresentationRoot("Views/ErrorDetailsDialog.axaml")),
            XDocument.Load(TestRepository.FromPresentationRoot("Views/MainWindowSettingsOverlay.axaml")),
            XDocument.Load(TestRepository.FromPresentationRoot("Views/SetupWizardOverlay.axaml")),
            XDocument.Load(TestRepository.FromPresentationRoot("Controls/ConfirmDialog.axaml")),
        };
        var actionButtons = documents
            .SelectMany(document => document.Descendants())
            .Where(element =>
                element.Name.LocalName == "Button"
                && HasAnyClass(
                    element,
                    "flat-action",
                    "primary-action",
                    "danger-action"))
            .ToArray();

        // 仅统计使用语义动作类（flat-action / primary-action / danger-action）的对话框动作按钮：
        // - 向导「上一步」使用 wizard-action tonal 样式、复核页「修改」使用 wizard-summary-edit 文本钮、
        //   头带「跳过」使用 wizard-skip 文本钮，均不计入本契约；向导「下一步/完成」仍计入。
        // - 更新说明失败时的「前往发布页」是页内恢复操作，独立于对话框底部动作。
        // 日志导出结果页的两个操作和错误详情的三个操作同样采用对话框按钮规格。
        Assert.Equal(28, actionButtons.Length);
        var recovery = Assert.Single(documents[0].Descendants(), element =>
            element.Attribute("Command")?.Value == "{Binding Dialogs.LauncherUpdate.OpenReleasePageCommand}");
        Assert.Equal("InlineMessage.Actions", recovery.Parent?.Name.LocalName);
        Assert.Equal("{StaticResource Launcher.Component.QuietAction.Theme}", recovery.Attribute("Theme")?.Value);
        Assert.All(
            actionButtons,
            button =>
            {
                Assert.True(HasClass(button, "dialog-action"));
                Assert.Null(button.Attribute("Height"));
                Assert.Null(button.Attribute("Width"));
                Assert.All(
                    button
                        .Descendants()
                        .Where(element => element.Name.LocalName == "MaterialIcon"),
                    icon =>
                    {
                        Assert.Equal(
                            "{StaticResource Launcher.Icon.Md}",
                            icon.Attribute("Width")?.Value);
                        Assert.Equal(
                            "{StaticResource Launcher.Icon.Md}",
                            icon.Attribute("Height")?.Value);
                    });
            });
    }

    [Fact]
    public void LogExportDialog_ExportButtonUsesExitToAppIcon()
    {
        var document = XDocument.Load(TestRepository.FromPresentationRoot("Views/MainWindowLogExportOverlay.axaml"));
        var exportButton = document
            .Descendants()
            .Single(element =>
                element.Name.LocalName == "Button"
                && element.Attribute("Command")?.Value == "{Binding LogExport.ExportCommand}");
        var buttonIcon = exportButton
            .Descendants()
            .Single(element => element.Name.LocalName is "MaterialIcon" or "IconLabel");

        Assert.Equal("ExitToApp", buttonIcon.Attribute("Kind")?.Value ?? buttonIcon.Attribute("IconKind")?.Value);
    }

    private static bool HasAnyClass(XElement element, params string[] classes) =>
        classes.Any(className => HasClass(element, className));

    private static bool HasClass(XElement element, string className) =>
        element.Attribute("Classes")?.Value
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Contains(className, StringComparer.Ordinal) ?? false;

    private static int FindStyleIndex(IReadOnlyList<XElement> styles, string selector) =>
        styles
            .Select((element, index) => (element, index))
            .Single(item => item.element.Attribute("Selector")?.Value == selector)
            .index;


    private static IReadOnlyDictionary<string, string> GetStyleSetters(
        XDocument document,
        string selector)
    {
        return document
            .Descendants()
            .Single(element =>
                element.Name.LocalName == "Style"
                && element.Attribute("Selector")?.Value == selector)
            .Elements()
            .Where(element => element.Name.LocalName == "Setter")
            .ToDictionary(
                element => element.Attribute("Property")?.Value
                    ?? throw new InvalidOperationException($"Setter in {selector} has no Property."),
                element => element.Attribute("Value")?.Value
                    ?? throw new InvalidOperationException($"Setter in {selector} has no Value."),
                StringComparer.Ordinal);
    }
}
