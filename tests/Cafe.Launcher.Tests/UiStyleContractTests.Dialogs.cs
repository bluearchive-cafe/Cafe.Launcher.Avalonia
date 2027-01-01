using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

// 对话框表面与遮罩层不变量：默认值与生成器声明同步，以及各层 z-index 严格有序。
public sealed partial class UiStyleContractTests
{
    [Fact]
    public void AppDialogSurfaceTokens_MatchGeneratorDeclaredDefaults()
    {
        var doc = LoadHostXaml("App.axaml");
        foreach (var (key, light, dark) in MaterialSchemeGenerator.DialogSurfaceDefaults.Concat(MaterialSchemeGenerator.NeutralContentDefaults))
        {
            Assert.Equal(light, ReadThemeBrushColor(doc, "Light", key));
            Assert.Equal(dark, ReadThemeBrushColor(doc, "Dark", key));
        }
    }

    [Fact]
    public void OverlayLayerConstants_AreStrictlyOrdered()
    {
        Assert.True(LauncherConstants.ZIndexSettings < LauncherConstants.ZIndexDialog);
        Assert.True(LauncherConstants.ZIndexDialog < LauncherConstants.ZIndexSetupWizard);
        Assert.True(LauncherConstants.ZIndexSetupWizard < LauncherConstants.ZIndexSetupWizardConfirmation);
        Assert.True(LauncherConstants.ZIndexSetupWizardConfirmation < LauncherConstants.ZIndexSnackbar);
    }
}
