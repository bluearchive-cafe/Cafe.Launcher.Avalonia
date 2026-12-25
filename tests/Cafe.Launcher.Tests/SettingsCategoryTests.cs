using System.ComponentModel;
using Cafe.Launcher.Composition;
using Cafe.Launcher.UI.Features.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class SettingsCategoryTests
{
    private static readonly string ResourceDirectory = Path.Combine(TestLocalizationHelper.FindProjectRoot(), "Resources");

    private static readonly string[] CategoryCodes =
    [
        SettingsCategoryCodes.General, SettingsCategoryCodes.Game, SettingsCategoryCodes.DownloadNetwork,
        SettingsCategoryCodes.Appearance, SettingsCategoryCodes.Advanced, SettingsCategoryCodes.About
    ];

    private static readonly string[] CategoryNameKeys =
    [
        "settingsCategoryGeneral", "settingsCategoryGame", "settingsCategoryDownloadNetwork",
        "settingsCategoryAppearance", "settingsCategoryAdvanced", "settingsCategoryAbout"
    ];

    private static readonly string[] CategoryDescriptionKeys =
    [
        "settingsCategoryGeneralDescription", "settingsCategoryGameDescription", "settingsCategoryDownloadNetworkDescription",
        "settingsCategoryAppearanceDescription", "settingsCategoryAdvancedDescription", "settingsCategoryAboutDescription"
    ];

    private static readonly string[] CategoryPropertyNames =
    [
        nameof(SettingsViewModel.IsGeneralCategorySelected), nameof(SettingsViewModel.IsGameCategorySelected),
        nameof(SettingsViewModel.IsDownloadNetworkCategorySelected), nameof(SettingsViewModel.IsAppearanceCategorySelected),
        nameof(SettingsViewModel.IsAdvancedCategorySelected), nameof(SettingsViewModel.IsAboutCategorySelected)
    ];

    [Theory]
    [InlineData(null, SettingsCategoryCodes.General)]
    [InlineData("", SettingsCategoryCodes.General)]
    [InlineData("GENERAL", SettingsCategoryCodes.General)]
    [InlineData("unknown", SettingsCategoryCodes.General)]
    [InlineData("general", "general")]
    [InlineData("game", "game")]
    [InlineData("download-network", "download-network")]
    [InlineData("appearance", "appearance")]
    [InlineData("advanced", "advanced")]
    [InlineData("about", "about")]
    public void Normalize_MapsValidAndInvalidCodes(string? code, string expected) =>
        Assert.Equal(expected, SettingsCategoryCodes.Normalize(code));

    [Fact]
    public void Selection_DefaultsToGeneralAndNormalizesUnknownCode()
    {
        using var scope = CreateSettingsViewModel();
        var vm = scope.ViewModel;

        Assert.Equal(SettingsCategoryCodes.General, vm.SelectedCategory);
        Assert.True(vm.IsGeneralCategorySelected);

        vm.SelectedCategory = SettingsCategoryCodes.Appearance;
        Assert.True(vm.IsAppearanceCategorySelected);
        Assert.False(vm.IsGeneralCategorySelected);

        vm.SelectedCategory = "ABOUT";
        Assert.Equal(SettingsCategoryCodes.General, vm.SelectedCategory);
    }

    [Fact]
    public void Selection_DoesNotChangeDraftAndSurvivesSnapshotLoading()
    {
        using var scope = CreateSettingsViewModel();
        var vm = scope.ViewModel;
        vm.LoadFromSnapshot(new LauncherSettings { Language = LauncherLanguages.English });
        vm.Editor.Current.Language = LauncherLanguages.Japanese;

        vm.SelectedCategory = SettingsCategoryCodes.DownloadNetwork;
        vm.LoadFromSnapshot(vm.Editor.GetSnapshot());

        Assert.Equal(SettingsCategoryCodes.DownloadNetwork, vm.SelectedCategory);
        Assert.Equal(LauncherLanguages.Japanese, vm.Editor.Current.Language);
    }

    [Fact]
    public void Options_AreRebuiltInFixedOrderWithLocalizedNamesAndIcons()
    {
        var localizer = new LocalizationService();
        localizer.SetLanguage(LauncherLanguages.English);
        var options = new SettingsOptionsViewModel(localizer);

        options.RefreshDisplayNames();

        Assert.Equal(CategoryCodes, options.SettingsCategories.Select(o => o.Code));
        Assert.Equal(
            [GameWindowModes.Default, GameWindowModes.Fullscreen, GameWindowModes.Windowed, GameWindowModes.Maximized, GameWindowModes.Minimized],
            new SettingsOptionsViewModel(localizer, isWindowsPlatform: true).GameWindowMode.Select(o => o.Code));
        Assert.Equal(
            [GameWindowModes.Default, GameWindowModes.Fullscreen, GameWindowModes.Windowed],
            new SettingsOptionsViewModel(localizer, isWindowsPlatform: false).GameWindowMode.Select(o => o.Code));
        Assert.All(options.SettingsCategories, o => Assert.False(string.IsNullOrWhiteSpace(o.DisplayName)));
        Assert.Equal(
            [
                ("CogOutline", "Cog"), ("GamepadSquareOutline", "GamepadSquare"),
                ("DownloadOutline", "Download"), ("PaletteOutline", "Palette"),
                ("Tune", "Tune"), ("InformationOutline", "Information")
            ],
            options.SettingsCategories.Select(o => (o.IconKind, o.SelectedIconKind)));
    }

    [Theory]
    [InlineData(LauncherLanguages.English)]
    [InlineData(LauncherLanguages.SimplifiedChinese)]
    [InlineData(LauncherLanguages.TraditionalChinese)]
    [InlineData(LauncherLanguages.Japanese)]
    public void CategoryLocalization_ResolvesNamesDescriptionsAndCatalog(string language)
    {
        var localizer = new LocalizationService();
        localizer.SetLanguage(language);
        using var strings = new LocalizedTextCatalog(localizer);

        foreach (var key in CategoryNameKeys)
        {
            Assert.NotEqual(key, localizer.Lookup(key));
            Assert.Equal(localizer.Lookup(key), strings[key]);
        }

        foreach (var key in CategoryDescriptionKeys)
        {
            Assert.NotEqual(key, localizer.Lookup(key));
        }

        Assert.Equal(localizer.T(LocalizationKeys.SettingsCategoryGeneral), strings["settingsCategoryGeneral"]);
    }

    [Theory]
    [InlineData("LauncherStrings.resx")]
    [InlineData("LauncherStrings.zh-Hans.resx")]
    [InlineData("LauncherStrings.zh-Hant.resx")]
    [InlineData("LauncherStrings.ja.resx")]
    public void CategoryLocaleFile_DefinesAllCategoryKeysDirectly(string fileName)
    {
        var resources = TestLocalizationHelper.ReadResx(Path.Combine(ResourceDirectory, fileName));
        Assert.NotNull(resources);

        foreach (var key in CategoryNameKeys.Concat(CategoryDescriptionKeys))
        {
            Assert.True(resources.TryGetValue(key, out var value));
            Assert.False(string.IsNullOrWhiteSpace(value));
        }
    }

    [Fact]
    public void Options_RefreshPreservesCollectionAndRebuildsLocalizedItems()
    {
        var localizer = new LocalizationService();
        localizer.SetLanguage(LauncherLanguages.English);
        var options = new SettingsOptionsViewModel(localizer);
        var collection = options.SettingsCategories;
        options.RefreshDisplayNames();
        var englishItems = collection.ToArray();
        var englishNames = englishItems.Select(item => item.DisplayName).ToArray();

        localizer.SetLanguage(LauncherLanguages.Japanese);
        options.RefreshDisplayNames();

        Assert.Same(collection, options.SettingsCategories);
        Assert.Equal(CategoryCodes, collection.Select(item => item.Code));
        Assert.Equal(englishItems.Length, collection.Count);
        Assert.All(collection, item => Assert.Contains(englishItems, old => ReferenceEquals(old, item)));
        Assert.NotEqual(englishNames, collection.Select(item => item.DisplayName).ToArray());
    }

    [Fact]
    public async Task Selection_ForEveryCategoryHasExactlyOneVisibleCategoryAndRaisesAllNotifications()
    {
        using var scope = CreateSettingsViewModel();
        var vm = scope.ViewModel;

        foreach (var code in CategoryCodes)
        {
            vm.SelectedCategory = code == SettingsCategoryCodes.General ? SettingsCategoryCodes.About : SettingsCategoryCodes.General;
            var (changed, runtimeChanged) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
            PropertyChangedEventHandler handler = (_, e) => { if (e.PropertyName is not null) changed.Add(e.PropertyName); };
            PropertyChangedEventHandler runtimeHandler = (_, e) => { if (e.PropertyName is not null) runtimeChanged.Add(e.PropertyName); };
            vm.PropertyChanged += handler;
            vm.GameRuntime.PropertyChanged += runtimeHandler;

            vm.SelectedCategory = code;
            if (code == SettingsCategoryCodes.Game)
            {
                await vm.GameRuntime.PendingStatusRefresh.WaitAsync(TimeSpan.FromSeconds(5));
            }

            vm.PropertyChanged -= handler;
            vm.GameRuntime.PropertyChanged -= runtimeHandler;
            Assert.Equal(7, changed.Count);
            Assert.Contains(nameof(SettingsViewModel.SelectedCategory), changed);
            if (code == SettingsCategoryCodes.Game)
            {
                Assert.Contains(nameof(SettingsGameRuntimeViewModel.StatusSummary), runtimeChanged);
                Assert.Contains(nameof(SettingsGameRuntimeViewModel.IsStatusRefreshing), runtimeChanged);
            }

            Assert.All(CategoryPropertyNames, name => Assert.Contains(name, changed));
            Assert.Single(
                new[] { vm.IsGeneralCategorySelected, vm.IsGameCategorySelected, vm.IsDownloadNetworkCategorySelected, vm.IsAppearanceCategorySelected, vm.IsAdvancedCategorySelected, vm.IsAboutCategorySelected },
                isSelected => isSelected);
        }
    }

    [Fact]
    public async Task Discard_RestoresDraftWithoutResettingSelection()
    {
        using var scope = CreateSettingsViewModel();
        var vm = scope.ViewModel;
        vm.LoadFromSnapshot(new LauncherSettings { Language = LauncherLanguages.English });
        vm.Editor.Current.Language = LauncherLanguages.Japanese;
        vm.SelectedCategory = SettingsCategoryCodes.DownloadNetwork;

        await vm.DiscardChangesAsync();

        Assert.Equal(LauncherLanguages.English, vm.Editor.Current.Language);
        Assert.Equal(SettingsCategoryCodes.DownloadNetwork, vm.SelectedCategory);
    }

    [Fact]
    public void Selection_PreservesCurrentDraftAndDirtyStateExactly()
    {
        using var scope = CreateSettingsViewModel();
        var vm = scope.ViewModel;
        vm.LoadFromSnapshot(new LauncherSettings { Language = LauncherLanguages.English, ProxyMode = ProxyModes.Direct });
        var current = vm.Editor.Current;
        (current.Language, current.ProxyMode) = (LauncherLanguages.Japanese, ProxyModes.System);
        var wasDirty = vm.Editor.IsDirty;

        vm.SelectedCategory = SettingsCategoryCodes.DownloadNetwork;

        Assert.Same(current, vm.Editor.Current);
        Assert.Equal(LauncherLanguages.Japanese, vm.Editor.Current.Language);
        Assert.Equal(ProxyModes.System, vm.Editor.Current.ProxyMode);
        Assert.Equal(wasDirty, vm.Editor.IsDirty);
    }

    [Fact]
    public async Task Selection_DoesNotSaveOrChangeSettingsFile()
    {
        using var scope = CreateSettingsViewModel();
        const string original = "{\"language\":\"en\"}";
        Directory.CreateDirectory(Path.GetDirectoryName(scope.SettingsPath)!);
        await File.WriteAllTextAsync(scope.SettingsPath, original);
        var followThrough = new RecordingFollowThrough();
        scope.ViewModel.SavedSettingsFollowThrough = followThrough;

        scope.ViewModel.SelectedCategory = SettingsCategoryCodes.About;

        Assert.Equal(0, followThrough.ApplyCount);
        Assert.Equal(0, followThrough.CompleteCount);
        Assert.Equal(original, await File.ReadAllTextAsync(scope.SettingsPath));
    }

    [Fact]
    public async Task SaveSettingsCommand_PreservesSelection()
    {
        using var scope = CreateSettingsViewModel();
        scope.ViewModel.LoadFromSnapshot(new LauncherSettings { Language = LauncherLanguages.English });
        scope.ViewModel.SelectedCategory = SettingsCategoryCodes.Appearance;
        scope.ViewModel.Editor.Current.Language = LauncherLanguages.Japanese;

        await scope.ViewModel.SaveSettingsCommand.ExecuteAsync(null);

        Assert.Equal(SettingsCategoryCodes.Appearance, scope.ViewModel.SelectedCategory);
        Assert.True(File.Exists(scope.SettingsPath));
    }

    [Fact]
    public async Task SaveSettingsCommand_EndsSavingStateAtPersistWhileFollowThroughRuns()
    {
        using var scope = CreateSettingsViewModel();
        scope.ViewModel.LoadFromSnapshot(new LauncherSettings { Language = LauncherLanguages.English });
        var (started, release) = BlockFollowThrough(scope.ViewModel);
        scope.ViewModel.Editor.Current.Language = LauncherLanguages.Japanese;
        Assert.True(scope.ViewModel.IsSettingsDirty);

        var saveTask = scope.ViewModel.SaveSettingsCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(scope.ViewModel.IsSaving);
        Assert.False(scope.ViewModel.IsSettingsDirty);
        Assert.False(saveTask.IsCompleted);
        Assert.True(File.Exists(scope.SettingsPath));

        release.SetResult();
        await saveTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(scope.ViewModel.IsSaving);
    }

    [Fact]
    public async Task SaveSettingsCommand_WhenFollowThroughFails_DoesNotReportSaveFailure()
    {
        using var scope = CreateSettingsViewModel();
        scope.ViewModel.LoadFromSnapshot(new LauncherSettings { Language = LauncherLanguages.English });
        var toasts = new List<ToastNotification>();
        scope.Provider.GetRequiredService<ToastService>().ToastRaised += toasts.Add;
        scope.ViewModel.SavedSettingsFollowThrough = new RecordingFollowThrough
        {
            OnComplete = () => Task.FromException(new InvalidOperationException("follow-through failed"))
        };
        scope.ViewModel.Editor.Current.Language = LauncherLanguages.Japanese;

        await scope.ViewModel.SaveSettingsCommand.ExecuteAsync(null);

        Assert.False(scope.ViewModel.IsSaving);
        Assert.False(scope.ViewModel.IsSettingsDirty);
        Assert.True(File.Exists(scope.SettingsPath));
        Assert.NotEqual(ToastSeverity.Error, Assert.Single(toasts).Severity);
    }

    [Fact]
    public async Task SaveSettingsCommand_AwaitsFollowThroughCompletion()
    {
        using var scope = CreateSettingsViewModel();
        scope.ViewModel.LoadFromSnapshot(new LauncherSettings());
        scope.ViewModel.Editor.Current.Language = LauncherLanguages.Japanese;
        var (started, release) = BlockFollowThrough(scope.ViewModel);

        var saveTask = scope.ViewModel.SaveSettingsCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(saveTask.IsCompleted);
        release.SetResult();
        await saveTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static (TaskCompletionSource Started, TaskCompletionSource Release) BlockFollowThrough(SettingsViewModel vm)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.SavedSettingsFollowThrough = new RecordingFollowThrough
        {
            OnComplete = async () => { started.SetResult(); await release.Task; }
        };
        return (started, release);
    }

    private static SettingsViewModelScope CreateSettingsViewModel()
    {
        var directory = TestDirectory.Create();
        var settingsPath = Path.Combine(directory, "settings.json");
        var services = new ServiceCollection();
        services.AddLauncherServices();
        services.Replace(ServiceDescriptor.Singleton(new LauncherSettingsService(TestDataRoot.ForFile(settingsPath))));
        var provider = services.BuildServiceProvider();
        return new SettingsViewModelScope(provider, provider.GetRequiredService<SettingsViewModel>(), settingsPath, directory);
    }

    private sealed class RecordingFollowThrough : ISavedSettingsFollowThrough
    {
        public Func<Task>? OnComplete { get; init; }
        public int ApplyCount { get; private set; }
        public int CompleteCount { get; private set; }

        public SavedSettingsHandoff Apply(LauncherSettings savedSettings)
        {
            ApplyCount++;
            return new SavedSettingsHandoff(savedSettings, null);
        }

        public Task CompleteAsync(SavedSettingsHandoff handoff)
        {
            CompleteCount++;
            return OnComplete?.Invoke() ?? Task.CompletedTask;
        }
    }

    private sealed class SettingsViewModelScope(
        ServiceProvider provider, SettingsViewModel viewModel, string settingsPath, TestDirectory directory) : IDisposable
    {
        public ServiceProvider Provider { get; } = provider;
        public SettingsViewModel ViewModel { get; } = viewModel;
        public string SettingsPath { get; } = settingsPath;
        public void Dispose() { Provider.Dispose(); directory.Dispose(); }
    }
}
