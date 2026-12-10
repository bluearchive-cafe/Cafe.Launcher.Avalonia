using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Services;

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

        // Same parameters on a different resource dictionary must still populate the new target.
        applier.ApplyScheme(secondResources, seed, ThemeColorVariants.TonalSpot, isDark: false, NeutralColorStrategies.BrandBlue);
        Assert.Equal(1, applier.SchemeBuildCount);
        Assert.True(applier.BrushMutationCount > mutationsAfterFirst);
        Assert.True(secondResources.TryGetResource("Launcher.Color.Primary", ThemeVariant.Default, out var primary));
        Assert.IsType<SolidColorBrush>(primary);

        // Changing isDark rebuilds and mutates the target.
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
