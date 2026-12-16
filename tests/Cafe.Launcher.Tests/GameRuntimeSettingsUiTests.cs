using System.Text.Json;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Tests;

[Collection(nameof(LocalizationServiceTestIsolation))]
public sealed class GameRuntimeSettingsUiTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);

    [Fact]
    public void SettingsGameSection_MangoHudChooseButtonsAndDiscoveryFailureMatchBindings()
    {
        var doc = XDocument.Load(TestRepository.InPresentation("Views", "SettingsGameSection.axaml"));
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        var row = Assert.Single(doc.Descendants(), e => e.Attribute(xaml + "Name")?.Value == "MangoHudSetting");
        Assert.Equal("{Binding Shell.IsLinuxPlatform}", row.Attribute("IsVisible")?.Value);
        var toggle = Assert.Single(row.Descendants(), e => e.Name.LocalName == "CheckBox");
        Assert.Equal("{Binding Settings.Editor.Current.GameRuntime.EnableMangoHud, Mode=TwoWay}", toggle.Attribute("IsChecked")?.Value);

        var chooseButtons = doc.Descendants()
            .Where(e => e.Name.LocalName == "Button" && e.Attribute("Command")?.Value is "{Binding Settings.GameRuntime.ChoosePrefixPathCommand}" or "{Binding Settings.GameRuntime.ChooseProtonPathCommand}")
            .ToArray();
        Assert.Equal(2, chooseButtons.Length);
        Assert.All(chooseButtons, b => Assert.Equal("{Binding Shell.I18n[choose]}", b.Attribute("AutomationProperties.Name")?.Value));
        Assert.Contains(doc.Descendants(), e => e.Attribute("Text")?.Value == "{Binding Shell.I18n[gameRuntimeProtonDiscoveryFailed]}");
    }

    [Fact]
    public void MangoHudSettingAndRunnerOptions_MatchEditingPersistenceAndLinuxRules()
    {
        var oldSettings = JsonSerializer.Deserialize<LauncherSettings>("{}")!;
        Assert.False(oldSettings.GameRuntime.EnableMangoHud);
        var editor = new SettingsEditor();
        editor.ApplySnapshot(oldSettings);

        editor.Current.GameRuntime.EnableMangoHud = true;
        Assert.Equal((true, false), (editor.IsDirty, editor.GetSavedSnapshot().GameRuntime.EnableMangoHud));
        editor.Discard();
        Assert.Equal((false, false), (editor.Current.GameRuntime.EnableMangoHud, editor.IsDirty));

        editor.Current.GameRuntime.EnableMangoHud = true;
        var json = JsonSerializer.Serialize(editor.GetSnapshot());
        Assert.Contains("\"enableMangoHud\":true", json, StringComparison.Ordinal);
        editor.ApplySnapshot(JsonSerializer.Deserialize<LauncherSettings>(json)!);
        Assert.Equal((true, true, false), (editor.Current.GameRuntime.EnableMangoHud, editor.GetSavedSnapshot().GameRuntime.EnableMangoHud, editor.IsDirty));

        var codes = new SettingsOptionsViewModel(new LocalizationService()).GameRuntimeRunner.Select(o => o.Code).ToList();
        Assert.Equal([GameRuntimeRunners.Auto, GameRuntimeRunners.Umu, GameRuntimeRunners.Wine], codes);
        Assert.DoesNotContain(GameRuntimeRunners.Native, codes);
    }

    [Fact]
    public async Task StatusSummary_FiltersVisibleRunnersFormatsUnsupportedAndRebuildsOnLanguageRefresh()
    {
        var localizer = new LocalizationService();
        var runtime = new StubGameRuntime([
            Entry("native", GameRunnerAvailabilityStatus.Available),
            Entry("umu", GameRunnerAvailabilityStatus.Available, version: "1.4.4", path: "/usr/bin/umu-run"),
            Entry("wine", GameRunnerAvailabilityStatus.NotFound, message: "wine was not found on PATH.")
        ]);
        using var settings = CreateSettings(runtime, localizer);

        settings.LoadFromSnapshot(new LauncherSettings());
        await settings.GameRuntime.PendingStatusRefresh.WaitAsync(WaitTimeout);

        var summary = settings.GameRuntime.StatusSummary;
        Assert.Contains(localizer.T(LocalizationKeys.GameRuntimeRunnerUmu), summary, StringComparison.Ordinal);
        Assert.Contains(localizer.T(LocalizationKeys.GameRuntimeStatusAvailable), summary, StringComparison.Ordinal);
        Assert.Contains(localizer.F(LocalizationKeys.GameRuntimeStatusDetailFormat, "/usr/bin/umu-run", "1.4.4"), summary, StringComparison.Ordinal);
        Assert.Contains(localizer.T(LocalizationKeys.GameRuntimeRunnerWine), summary, StringComparison.Ordinal);
        Assert.Contains(localizer.T(LocalizationKeys.GameRuntimeStatusNotFound), summary, StringComparison.Ordinal);
        Assert.DoesNotContain(localizer.T(LocalizationKeys.GameRuntimeRunnerNative), summary, StringComparison.Ordinal);

        Assert.Equal(
            localizer.F(LocalizationKeys.GameRuntimeStatusEntryFormat, localizer.T(LocalizationKeys.GameRuntimeRunnerWine), localizer.T(LocalizationKeys.GameRuntimeStatusUnsupported)),
            settings.GameRuntime.BuildStatusSummary([Entry("wine", GameRunnerAvailabilityStatus.Unsupported, message: "Wine requires Linux.")]));

        runtime.Entries = [Entry("umu", GameRunnerAvailabilityStatus.NotFound, message: "umu-run was not found on PATH.")];
        settings.GameRuntime.RefreshStatus();
        await settings.GameRuntime.PendingStatusRefresh.WaitAsync(WaitTimeout);
        Assert.Contains(localizer.T(LocalizationKeys.GameRuntimeStatusNotFound), settings.GameRuntime.StatusSummary, StringComparison.Ordinal);

        runtime.Entries = [Entry("umu", GameRunnerAvailabilityStatus.Available, version: "1.4.4", path: "/usr/bin/umu-run")];
        settings.GameRuntime.RefreshStatus();
        await settings.GameRuntime.PendingStatusRefresh.WaitAsync(WaitTimeout);
        Assert.Contains("1.4.4", settings.GameRuntime.StatusSummary, StringComparison.Ordinal);

        settings.RefreshLocalizedText();
        Assert.Contains("1.4.4", settings.GameRuntime.StatusSummary, StringComparison.Ordinal);
        Assert.Contains(localizer.T(LocalizationKeys.GameRuntimeStatusAvailable), settings.GameRuntime.StatusSummary, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "/home/player/prefix")]
    [InlineData(false, "/home/player/GE-Proton")]
    [InlineData(true, null)]
    [InlineData(false, " ")]
    public async Task ChooseRuntimeFolder_OnlyEditsDraftAndCancellationPreservesPath(bool prefix, string? picked)
    {
        var picker = new StubFilePickerService { FolderPicker = (_, start) => { Assert.Equal("/original", start); return Task.FromResult(picked); } };
        using var settings = CreateSettings(picker: picker);
        var snapshot = new LauncherSettings();
        snapshot.GameRuntime.PrefixPath = snapshot.GameRuntime.ProtonPath = "/original";
        settings.LoadFromSnapshot(snapshot);

        await (prefix ? settings.GameRuntime.ChoosePrefixPathCommand : settings.GameRuntime.ChooseProtonPathCommand).ExecuteAsync(null);

        Assert.Equal(string.IsNullOrWhiteSpace(picked) ? "/original" : picked, prefix ? settings.Editor.Current.GameRuntime.PrefixPath : settings.Editor.Current.GameRuntime.ProtonPath);
        Assert.Equal(((string?)"/original", (string?)"/original"), (settings.Editor.GetSavedSnapshot().GameRuntime.PrefixPath, settings.Editor.GetSavedSnapshot().GameRuntime.ProtonPath));

        await settings.DiscardChangesAsync();
        await settings.GameRuntime.PendingStatusRefresh.WaitAsync(WaitTimeout);
        Assert.Equal(((string?)"/original", (string?)"/original", false), (settings.Editor.Current.GameRuntime.PrefixPath, settings.Editor.Current.GameRuntime.ProtonPath, settings.IsSettingsDirty));
    }

    [Fact]
    public async Task ProtonBuilds_DiscoverySelectionAndFailureRecovery()
    {
        using var directory = TestDirectory.Create();
        var buildPath = directory.Sub("GE-Proton");
        Directory.CreateDirectory(buildPath);
        File.WriteAllText(Path.Combine(buildPath, "proton"), "#!/bin/sh");
        using var settings = CreateSettings(discovery: new ProtonBuildDiscovery([directory.Path]));

        settings.LoadFromSnapshot(new LauncherSettings());
        await settings.GameRuntime.PendingStatusRefresh.WaitAsync(WaitTimeout);
        var build = Assert.Single(settings.GameRuntime.Builds);
        Assert.Equal((true, (string?)null, false), (settings.GameRuntime.HasBuilds, settings.GameRuntime.SelectedBuild, settings.IsSettingsDirty));

        settings.GameRuntime.SelectedBuild = build.Code;
        Assert.Equal(((string?)buildPath, true, (string?)build.Code), (settings.Editor.Current.GameRuntime.ProtonPath, settings.IsSettingsDirty, settings.GameRuntime.SelectedBuild));
        Assert.True(string.IsNullOrEmpty(settings.Editor.GetSavedSnapshot().GameRuntime.ProtonPath));

        settings.Editor.Current.GameRuntime.ProtonPath = "/custom/build";
        settings.GameRuntime.SelectedBuild = null;
        Assert.Equal(((string?)"/custom/build", (string?)null), (settings.Editor.Current.GameRuntime.ProtonPath, settings.GameRuntime.SelectedBuild));

        await settings.DiscardChangesAsync();
        await settings.GameRuntime.PendingStatusRefresh.WaitAsync(WaitTimeout);
        Assert.Equal(((string?)null, false), (settings.GameRuntime.SelectedBuild, settings.IsSettingsDirty));

        var discovery = new StubProtonBuildDiscovery();
        discovery.Responses.Enqueue(() => throw new IOException("scan failed"));
        using var retrySettings = CreateSettings(discovery: discovery);
        retrySettings.GameRuntime.RefreshStatusCommand.Execute(null);
        await retrySettings.GameRuntime.PendingStatusRefresh.WaitAsync(WaitTimeout);
        Assert.Equal((true, false, false), (retrySettings.GameRuntime.BuildDiscoveryFailed, retrySettings.GameRuntime.HasBuilds, retrySettings.GameRuntime.IsStatusRefreshing));

        discovery.Responses.Enqueue(() => [new ProtonBuild("GE-Proton", "/tools/GE-Proton")]);
        retrySettings.GameRuntime.RefreshStatusCommand.Execute(null);
        await retrySettings.GameRuntime.PendingStatusRefresh.WaitAsync(WaitTimeout);
        Assert.False(retrySettings.GameRuntime.BuildDiscoveryFailed);
        Assert.Equal("/tools/GE-Proton", Assert.Single(retrySettings.GameRuntime.Builds).Code);
    }

    [Fact]
    public async Task GameRuntime_WhenDraftRuntimeIsReplaced_RefreshesSelectionAndProbesNewRunner()
    {
        var runtime = new StubGameRuntime([]);
        using var settings = CreateSettings(runtime);
        var changes = new List<string?>();
        settings.GameRuntime.PropertyChanged += (_, change) => changes.Add(change.PropertyName);
        settings.Editor.Current.GameRuntime = new GameRuntimeSettings
        {
            Runner = GameRuntimeRunners.Wine,
            RunnerPath = "/custom/wine",
            ProtonPath = "/tools/Proton"
        };
        await settings.GameRuntime.PendingStatusRefresh.WaitAsync(WaitTimeout);

        Assert.Contains(nameof(SettingsGameRuntimeViewModel.IsRunnerPathEnabled), changes);
        Assert.Contains(nameof(SettingsGameRuntimeViewModel.SelectedBuild), changes);
        Assert.True(settings.GameRuntime.IsRunnerPathEnabled);
        Assert.Equal("/custom/wine", runtime.LastConfiguration?.RunnerPath);
    }

    [Fact]
    public void SelectedProtonBuild_MatchesPathIgnoringTrailingSeparator()
    {
        using var settings = CreateSettings();
        var build = new SettingOption { DisplayName = "GE-Proton", Code = "/tools/GE-Proton" };
        settings.GameRuntime.Builds = [build];
        Assert.Null(settings.GameRuntime.SelectedBuild);

        settings.Editor.Current.GameRuntime.ProtonPath = build.Code + Path.DirectorySeparatorChar;

        Assert.Equal(build.Code, settings.GameRuntime.SelectedBuild);
    }

    [Fact]
    public async Task RefreshStatus_PreventsStaleDiscoveryAndStatusOverwritesAndHandlesDraftAndErrors()
    {
        using var gate = new ManualResetEventSlim();
        using var firstStarted = new ManualResetEventSlim();
        var discovery = new StubProtonBuildDiscovery();
        discovery.Responses.Enqueue(() => { firstStarted.Set(); gate.Wait(WaitTimeout); return [new ProtonBuild("stale", "/stale/GE-Proton")]; });
        discovery.Responses.Enqueue(() => [new ProtonBuild("latest", "/latest/GE-Proton")]);
        using var discoverySettings = CreateSettings(discovery: discovery);

        discoverySettings.GameRuntime.RefreshStatus();
        var staleDiscovery = discoverySettings.GameRuntime.PendingStatusRefresh;
        Assert.True(firstStarted.Wait(WaitTimeout));
        Assert.True(discoverySettings.GameRuntime.IsStatusRefreshing);
        discoverySettings.GameRuntime.RefreshStatus();
        await discoverySettings.GameRuntime.PendingStatusRefresh.WaitAsync(WaitTimeout);
        Assert.False(discoverySettings.GameRuntime.IsStatusRefreshing);
        Assert.Equal("/latest/GE-Proton", Assert.Single(discoverySettings.GameRuntime.Builds).Code);
        gate.Set();
        await staleDiscovery.WaitAsync(WaitTimeout);
        Assert.Equal("/latest/GE-Proton", Assert.Single(discoverySettings.GameRuntime.Builds).Code);

        var localizer = new LocalizationService();
        var first = new TaskCompletionSource<IReadOnlyList<GameRuntimeStatusEntry>>();
        var runtime = new StubGameRuntime([]) { Respond = (_, _) => first.Task };
        using var settings = CreateSettings(runtime, localizer);

        settings.GameRuntime.RefreshStatus();
        var staleStatus = settings.GameRuntime.PendingStatusRefresh;
        runtime.Respond = null;
        settings.GameRuntime.RefreshStatus();
        await settings.GameRuntime.PendingStatusRefresh.WaitAsync(WaitTimeout);
        var latestSummary = settings.GameRuntime.StatusSummary;
        first.SetResult([Entry("umu", GameRunnerAvailabilityStatus.Available, path: "/stale/umu")]);
        await staleStatus.WaitAsync(WaitTimeout);
        Assert.Equal(latestSummary, settings.GameRuntime.StatusSummary);
        Assert.DoesNotContain("/stale/umu", settings.GameRuntime.StatusSummary, StringComparison.Ordinal);

        settings.Editor.Current.GameRuntime.Runner = GameRuntimeRunners.Wine;
        settings.Editor.Current.GameRuntime.RunnerPath = "/custom/wine";
        await settings.GameRuntime.PendingStatusRefresh.WaitAsync(WaitTimeout);
        Assert.Equal(((string?)GameRuntimeRunners.Wine, (string?)"/custom/wine", false), (runtime.LastConfiguration?.PreferredRunnerId, runtime.LastConfiguration?.RunnerPath, settings.GameRuntime.HasBuilds));
        Assert.Empty(settings.GameRuntime.Builds);

        runtime.Respond = (_, _) => throw new IOException("probe failed");
        settings.GameRuntime.RefreshStatusCommand.Execute(null);
        await settings.GameRuntime.PendingStatusRefresh.WaitAsync(WaitTimeout);
        var failedText = localizer.T(LocalizationKeys.GameRuntimeStatusFailed);
        Assert.Equal(failedText, settings.GameRuntime.StatusSummary);
        settings.RefreshLocalizedText();
        Assert.Equal(failedText, settings.GameRuntime.StatusSummary);

        runtime.Respond = null;
        settings.GameRuntime.RefreshStatusCommand.Execute(null);
        await settings.GameRuntime.PendingStatusRefresh.WaitAsync(WaitTimeout);
        Assert.Equal(string.Empty, settings.GameRuntime.StatusSummary);
    }

    private static GameRuntimeStatusEntry Entry(string id, GameRunnerAvailabilityStatus status, string? version = null, string? path = null, string? message = null) =>
        new(id, new GameRunnerAvailability(status, Version: version, ExecutablePath: path, Message: message));

    private static SettingsViewModel CreateSettings(IGameRuntime? runtime = null, LocalizationService? localizer = null, IFilePickerService? picker = null, IProtonBuildDiscovery? discovery = null)
    {
        localizer ??= new LocalizationService();
        var editor = new SettingsEditor();
        var options = new SettingsOptionsViewModel(localizer);
        var filePicker = picker ?? new StubFilePickerService();
        return new(null!, localizer, null!, null!, null!, null!, null!, null!,
            options,
            new SettingsAppearanceViewModel(editor, new ThemeApplier()),
            new SettingsGameRuntimeViewModel(editor, options, localizer, runtime ?? new StubGameRuntime([]), filePicker, discovery ?? new ProtonBuildDiscovery([])),
            new RecordingErrorHandlingService(),
            filePicker);
    }

    private sealed class StubProtonBuildDiscovery : IProtonBuildDiscovery
    {
        public Queue<Func<IReadOnlyList<ProtonBuild>>> Responses { get; } = new();
        public IReadOnlyList<ProtonBuild> Discover() => Responses.Count > 0 ? Responses.Dequeue()() : [];
    }

    private sealed class StubGameRuntime(IReadOnlyList<GameRuntimeStatusEntry> entries) : IGameRuntime
    {
        public IReadOnlyList<GameRuntimeStatusEntry> Entries { get; set; } = entries;
        public GameRuntimeConfiguration? LastConfiguration { get; private set; }
        public Func<GameRuntimeConfiguration, CancellationToken, Task<IReadOnlyList<GameRuntimeStatusEntry>>>? Respond { get; set; }

        public Task<GameRuntimeLaunchResult> LaunchAsync(GameLaunchRequest request, GameRuntimeConfiguration configuration, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("StubGameRuntime never launches games.");

        public Task<IReadOnlyList<GameRuntimeStatusEntry>> GetStatusesAsync(GameRuntimeConfiguration configuration, CancellationToken cancellationToken = default)
        {
            LastConfiguration = configuration;
            return Respond?.Invoke(configuration, cancellationToken) ?? Task.FromResult(Entries);
        }
    }
}
