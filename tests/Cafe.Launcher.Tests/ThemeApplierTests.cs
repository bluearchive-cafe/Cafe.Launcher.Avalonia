using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Tests;

public sealed class ThemeApplierTests
{
    [Fact]
    public void ApplyScheme_SameParametersAndResourceTarget_ShortCircuitsWithoutRebuildingOrMutatingBrushes()
    {
        var resources = new ResourceDictionary();
        using var applier = new ThemeApplier();
        var seed = Color.Parse("#FF2E7DF6");

        applier.ApplyScheme(resources, seed, ThemeColorVariants.TonalSpot, isDark: false, NeutralColorStrategies.BrandBlue);
        var buildCountAfterFirst = applier.SchemeBuildCount;
        var mutationCountAfterFirst = applier.BrushMutationCount;

        applier.ApplyScheme(resources, seed, ThemeColorVariants.TonalSpot, isDark: false, NeutralColorStrategies.BrandBlue);

        Assert.Equal(1, buildCountAfterFirst);
        Assert.True(mutationCountAfterFirst > 0);
        Assert.Equal(1, applier.SchemeBuildCount);
        Assert.Equal(mutationCountAfterFirst, applier.BrushMutationCount);
    }

    [Fact]
    public void ApplyScheme_WhenParametersOrResourceTargetChange_ReappliesScheme()
    {
        var firstResources = new ResourceDictionary();
        var secondResources = new ResourceDictionary();
        using var applier = new ThemeApplier();
        var seed = Color.Parse("#FF2E7DF6");

        applier.ApplyScheme(firstResources, seed, ThemeColorVariants.TonalSpot, isDark: false, NeutralColorStrategies.BrandBlue);
        var mutationsAfterFirst = applier.BrushMutationCount;

        // 相同参数应用到另一个资源字典时，仍需填充新的目标字典。
        applier.ApplyScheme(secondResources, seed, ThemeColorVariants.TonalSpot, isDark: false, NeutralColorStrategies.BrandBlue);
        Assert.Equal(1, applier.SchemeBuildCount);
        Assert.True(applier.BrushMutationCount > mutationsAfterFirst);
        Assert.True(secondResources.TryGetResource("Launcher.Color.Primary", ThemeVariant.Default, out var primary));
        Assert.IsType<SolidColorBrush>(primary);

        // 切换 isDark 会重新构建配色方案并更新目标画刷。
        applier.ApplyScheme(secondResources, seed, ThemeColorVariants.TonalSpot, isDark: true, NeutralColorStrategies.BrandBlue);
        Assert.Equal(2, applier.SchemeBuildCount);
    }

    [Fact]
    public void ApplyScheme_WhenBrushWasExternallyMutated_RestoresBrushWithoutRebuildingScheme()
    {
        var resources = new ResourceDictionary();
        using var applier = new ThemeApplier();
        var seed = Color.Parse("#FF2E7DF6");

        applier.ApplyScheme(resources, seed, ThemeColorVariants.TonalSpot, isDark: false, NeutralColorStrategies.BrandBlue);
        Assert.True(resources.TryGetResource("Launcher.Color.Primary.Soft", ThemeVariant.Default, out var existing));
        var brush = Assert.IsType<SolidColorBrush>(existing);
        var expectedOpacity = brush.Opacity;
        brush.Opacity = 0.1;
        var mutationsBeforeRestore = applier.BrushMutationCount;

        applier.ApplyScheme(resources, seed, ThemeColorVariants.TonalSpot, isDark: false, NeutralColorStrategies.BrandBlue);

        Assert.Equal(1, applier.SchemeBuildCount);
        Assert.Equal(mutationsBeforeRestore + 1, applier.BrushMutationCount);
        Assert.Equal(expectedOpacity, brush.Opacity);
    }
}
