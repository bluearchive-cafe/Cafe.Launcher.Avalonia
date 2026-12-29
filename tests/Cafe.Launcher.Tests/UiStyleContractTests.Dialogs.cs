using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

// Dialog surface and overlay invariants: ADR-010 default sync and z-index ordering.
public sealed partial class UiStyleContractTests
{
    [Fact]
    public void AppDialogSurfaceTokens_MatchGeneratorDeclaredDefaults() // ADR-010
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
        Assert.True(LauncherConstants.ZIndexSetupWizardConfirmation < LauncherConstants.ZIndexToast);
    }
}
