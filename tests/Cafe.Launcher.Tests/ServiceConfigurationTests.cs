using Cafe.Launcher.UI;
using Cafe.Launcher.UI.Features.Shell;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.Composition;
using Cafe.Launcher.Constants;
using Cafe.Launcher.Core.Composition;
using Cafe.Launcher.UI.Services.Diagnostics;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;
using Microsoft.Extensions.DependencyInjection;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

public sealed class ServiceConfigurationTests : IDisposable
{
    private readonly TestDirectory tempDir = TestDirectory.Create();

    [Fact]
    public async Task MainWindowViewModel_BackgroundUpdateUsesExplicitSettings()
    {
        var services = CreateServices();
        await using var provider = services.BuildServiceProvider();
        using var viewModel = provider.GetRequiredService<MainWindowViewModel>();
        var previewSettings = viewModel.Settings.Editor.GetSnapshot();
        previewSettings.BackgroundSource = BackgroundSources.Bundled;
        previewSettings.BackgroundFit = BackgroundFits.Fill;

        await viewModel.Background.UpdateBackgroundImageAsync(
            previewSettings,
            null,
            CancellationToken.None);

        Assert.Equal(global::Avalonia.Media.Stretch.Fill, viewModel.Background.BackgroundStretch);
    }

    [Fact]
    public async Task MainWindowViewModel_RequestRepairOpensItsRepairDialog()
    {
        var services = CreateServices();
        await using var provider = services.BuildServiceProvider();
        using var viewModel = provider.GetRequiredService<MainWindowViewModel>();
        viewModel.Operations.ApplySnapshot(new LauncherStatusSnapshot
        {
            RuntimeState = LauncherRuntimeState.Ready
        });

        await viewModel.Operations.RequestRepairCommand.ExecuteAsync(null);

        Assert.True(viewModel.Dialogs.RepairConfirm.IsVisible);
        Assert.False(string.IsNullOrWhiteSpace(viewModel.Dialogs.RepairConfirm.Message));
    }

    [Fact]
    public async Task MainWindowViewModel_StartGame_PresentsCoreManifestDamageAsRepairConfirmation()
    {
        var gamePath = tempDir.Sub("game");
        Directory.CreateDirectory(gamePath);
        await File.WriteAllTextAsync(Path.Combine(gamePath, "BlueArchive.exe"), "");
        await using var provider = CreateServices().BuildServiceProvider();
        using var viewModel = provider.GetRequiredService<MainWindowViewModel>();
        viewModel.Shell.IsBusy = false;
        viewModel.Operations.ApplySnapshot(new LauncherStatusSnapshot
        {
            RuntimeState = LauncherRuntimeState.Ready,
            Settings = new LauncherSettings { LaunchCheckMode = LaunchCheckModes.LocalManifest },
            LocalGame = new LocalInstallationState
            {
                Kind = LocalInstallationStateKind.Valid,
                GamePath = gamePath,
                GameConfig = new GameLauncherConfig { Name = "BlueArchive" },
                Manifest = new LocalManifest { Files = [new ManifestFile { Path = "missing.bin", Size = "4" }] }
            }
        });

        await viewModel.Operations.StartGameCommand.ExecuteAsync(null);

        var localizer = provider.GetRequiredService<LocalizationService>();
        Assert.Equal(localizer.F(LocalizationKeys.ManifestValidationFailed, 1, 0), viewModel.Shell.LaunchCheckValueText);
        Assert.True(viewModel.Dialogs.RepairConfirm.IsVisible);
        Assert.Equal(localizer.T(LocalizationKeys.LaunchDamageRepairPrompt), viewModel.Dialogs.RepairConfirm.Message);
        Assert.False(viewModel.Shell.IsBusy);
    }

    [Fact]
    public async Task GameOperationExecutor_WhenGameStartsDuringUninstallScan_ProtectsBothTargetsAndCleanup()
    {
        var profile = LauncherProfiles.BlueArchiveJapan;
        var gamePath = Path.Combine(tempDir, profile.RootFolderName, profile.GameFolderName);
        Directory.CreateDirectory(gamePath);
        var prefix = new GameCompatibilityPaths(tempDir.DataRoot).GetDefaultGameCompatibilityRoot(profile.RuntimeId);
        Directory.CreateDirectory(prefix);
        var marker = Path.Combine(prefix, "prefix-marker");
        await File.WriteAllTextAsync(marker, "keep");
        var shortcut = new TestGameShortcutService();
        var scanning = false;
        var services = new ServiceCollection();
        services.AddLauncherServices(launcherDataRoot: tempDir.DataRoot);
        services.AddSingleton<IGameShortcutService>(shortcut);
        services.AddSingleton<IGameProcessTracker>(new GameProcessTracker((_, _) =>
            Task.FromResult<IReadOnlyList<string>>(scanning ? ["BlueArchive"] : [])));
        await using var provider = services.BuildServiceProvider();
        var store = provider.GetRequiredService<ILocalInstallationStateStore>();
        var local = await store.CommitAsync(gamePath, new LocalInstallationStateCommit(
            "1.0.0", "manifest.json", "BlueArchive", [], []));
        Assert.Equal(LocalInstallationStateKind.Valid, local.Kind);
        var executor = provider.GetRequiredService<IGameOperationExecutor>();
        Assert.IsType<GameUninstallResult.Validated>(await executor.ValidateUninstallAsync(gamePath));
        var snapshot = new LauncherStatusSnapshot { RuntimeState = LauncherRuntimeState.Ready, LocalGame = local };
        var attempt = GameOperationAttempt.Evaluate(GameOperation.Uninstall, snapshot).Attempt;
        Assert.NotNull(attempt);

        var result = await executor.UninstallAsync(attempt, UninstallScope.GameDirectoryAndManagedCompatibility,
            update => scanning |= update.Stage == GameOperationStage.UninstallScanning);

        var blocked = Assert.IsType<GameUninstallResult.ProcessBlocked>(result);
        Assert.Equal("BlueArchive", Assert.Single(Assert.IsType<GameProcessBlock.Running>(blocked.Block).Names));
        Assert.Equal(LocalInstallationStateKind.Valid, (await store.ReadAsync(gamePath)).Kind);
        Assert.True(File.Exists(marker));
        Assert.Equal(0, shortcut.DeleteCallCount);
    }

    [Fact]
    public async Task GameOperationExecutor_WhenNewContentPreventsDirectoryRemoval_PreservesLeftoversAndWaitsForDesktopCleanup()
    {
        var profile = LauncherProfiles.BlueArchiveJapan;
        var gamePath = Path.Combine(tempDir, profile.RootFolderName, profile.GameFolderName);
        Directory.CreateDirectory(gamePath);
        var shortcut = new TestGameShortcutService { DeletionResult = new(GameShortcutStatus.Failed, "access denied") };
        var services = new ServiceCollection();
        services.AddLauncherServices(launcherDataRoot: tempDir.DataRoot);
        services.AddSingleton<IGameShortcutService>(shortcut);
        services.AddSingleton<IGameProcessTracker>(TestGameProcessTracker.None());
        await using var provider = services.BuildServiceProvider();
        var store = provider.GetRequiredService<ILocalInstallationStateStore>();
        var local = await store.CommitAsync(gamePath, new LocalInstallationStateCommit(
            "1.0.0", "manifest.json", "BlueArchive", [], []));
        var snapshot = new LauncherStatusSnapshot { RuntimeState = LauncherRuntimeState.Ready, LocalGame = local };
        var executor = provider.GetRequiredService<IGameOperationExecutor>();
        var footprint = await executor.MeasureUninstallFootprintAsync(snapshot);
        var attempt = GameOperationAttempt.Evaluate(GameOperation.Uninstall, snapshot).Attempt;
        Assert.NotNull(attempt);
        var updates = new List<GameOperationProgress>();
        var addedAfterScan = Path.Combine(gamePath, "late-file");

        var outcome = await executor.UninstallAsync(attempt, UninstallScope.GameDirectory, update =>
        {
            updates.Add(update);
            if (update.Stage == GameOperationStage.Uninstalling && update.ProcessedEntryCount == 0)
            {
                File.WriteAllText(addedAfterScan, "keep");
            }
            if (update.Progress == 100) Assert.Equal(1, shortcut.DeleteCallCount);
        });

        var completed = Assert.IsType<GameUninstallResult.Completed>(outcome);
        Assert.Equal(gamePath, Assert.Single(completed.Removal.Leftovers));
        Assert.Equal(footprint.InstallDirectoryBytes, completed.Removal.RemovedBytes);
        Assert.True(File.Exists(addedAfterScan));
        Assert.Same(snapshot, shortcut.LastSnapshot);
        Assert.Equal(1, shortcut.DeleteCallCount);
        Assert.All(updates, update =>
        {
            Assert.Equal(GameOperationKind.Uninstall, update.OperationKind);
            Assert.True(update.IsRunning);
            Assert.False(update.CanPause);
            Assert.False(update.CanStop);
        });
        Assert.Equal(GameOperationStage.UninstallScanning, updates[0].Stage);
        Assert.Contains(updates, update => update.Stage == GameOperationStage.Uninstalling && update.Progress == 95);
        Assert.Equal(GameOperationStage.UninstallCleanup, updates[^1].Stage);
        Assert.Equal(100, updates[^1].Progress);
        Assert.Equal(updates[^1].TotalEntryCount, updates[^1].ProcessedEntryCount);
    }

    [Fact]
    public async Task MainWindowViewModel_ConfirmRepairStartsRepairOperation()
    {
        var services = CreateServices();
        await using var provider = services.BuildServiceProvider();
        using var viewModel = provider.GetRequiredService<MainWindowViewModel>();
        viewModel.Operations.ApplySnapshot(new LauncherStatusSnapshot
        {
            Settings = new LauncherSettings
            {
                GamePath = Path.Combine(tempDir, LauncherProfiles.BlueArchiveJapan.RootFolderName, LauncherProfiles.BlueArchiveJapan.GameFolderName)
            },
            RuntimeState = LauncherRuntimeState.Ready,
            Remote = new LauncherRemoteState
            {
                GameConfig = new GameConfigResponse()
            }
        });
        viewModel.Shell.IsBusy = false;
        viewModel.Dialogs.RepairConfirm.Show("repair");

        Assert.NotNull(viewModel.ModalHost.Top);
        Assert.Equal(ModalKind.RepairConfirmation, viewModel.ModalHost.Top!.Kind);
        Assert.True(viewModel.ModalHost.HasEntries);

        await viewModel.Dialogs.RepairConfirm.ConfirmCommand.ExecuteAsync(null);

        Assert.False(viewModel.Dialogs.RepairConfirm.IsVisible);
        Assert.Null(viewModel.ModalHost.Top);
        Assert.True(viewModel.Operations.IsTaskCardVisible);
        Assert.True(viewModel.Operations.HasTaskResult);
    }

    [Fact]
    public async Task MainWindowViewModel_UsesSharedSingleWindowStateViewModels()
    {
        var services = CreateServices();
        await using var provider = services.BuildServiceProvider();
        using var viewModel = provider.GetRequiredService<MainWindowViewModel>();

        Assert.Same(provider.GetRequiredService<ShellViewModel>(), viewModel.Shell);
        Assert.Same(provider.GetRequiredService<RemoteContentViewModel>(), viewModel.RemoteContent);
        Assert.Same(provider.GetRequiredService<GameOperationsViewModel>(), viewModel.Operations);
    }

    [Fact]
    public void AddLauncherServices_RegistersShellLifecycleThroughOneDisposableServiceDescriptor()
    {
        var services = CreateServices();

        var runtimeDescriptor = Assert.Single(
            services,
            descriptor => descriptor.ServiceType == typeof(ShellLifecycle));

        Assert.Equal(typeof(ShellLifecycle), runtimeDescriptor.ImplementationType);
    }

    [Fact]
    public void AddLauncherServices_RegistersFilePickerThroughSharedConcreteAndInterfaceInstance()
    {
        var services = CreateServices();
        using var provider = services.BuildServiceProvider();

        var concreteService = provider.GetRequiredService<WindowFilePickerService>();
        var interfaceService = provider.GetRequiredService<IFilePickerService>();

        Assert.Same(concreteService, interfaceService);
    }

    [Fact]
    public async Task MainWindowViewModel_Dispose_LeavesContainerOwnedViewModelsForProvider()
    {
        var services = CreateServices();
        await using var provider = services.BuildServiceProvider();
        var viewModel = provider.GetRequiredService<MainWindowViewModel>();
        var notificationCount = 0;
        viewModel.Settings.PropertyChanged += (_, eventArgs) =>
        {
            if (eventArgs.PropertyName == nameof(SettingsViewModel.IsSettingsDirty))
            {
                notificationCount++;
            }
        };

        viewModel.Dispose();
        viewModel.Settings.Editor.Current.Language = LauncherLanguages.Japanese;

        Assert.Equal(1, notificationCount);
    }

    /// <summary>
    /// 状态加载不再配置任何东西：HTTP/2 偏好由容器上的一次闭包按租约读取已保存快照
    /// （见 ADR-028）。这条用例守的是「保存设置之后新建的租约立刻跟随」这条链——把组合根的
    /// 闭包写死为 true，或退回按类型注册（容器对未注册的可选参数会回退到声明默认值）
    /// 即变红。放在本文件：它断言的是组合根接线，不是某个服务的职责。
    /// </summary>
    [Fact]
    public async Task SavedHttp2Setting_IsReadByLeasesCreatedAfterwards_WithoutAnyPush()
    {
        await using var provider = CreateServices().BuildServiceProvider();
        var writer = provider.GetRequiredService<ISavedSettingsWriter>();
        using var factory = provider.GetRequiredService<HttpClientFactory>();

        foreach (var (enabled, expected) in new[]
                 {
                     (false, HttpVersion.Version11),
                     (true, HttpVersion.Version20)
                 })
        {
            await writer.ReplaceAsync(new LauncherSettings { EnableHttp2 = enabled });

            using var lease = await factory.CreateLeaseAsync(ProxyModes.Direct);

            Assert.Equal(expected, lease.Client.DefaultRequestVersion);
            Assert.Equal(HttpVersionPolicy.RequestVersionOrLower, lease.Client.DefaultVersionPolicy);
        }
    }

    /// <summary>
    /// 「允许本机/内网地址」与 HTTP/2 偏好走同一条组合根闭包：按使用时机读取已保存
    /// 快照（ADR-028）。退回按类型注册时容器会回退到可选参数的默认值，开关永远读不到，
    /// 这条用例即变红。
    /// </summary>
    [Fact]
    public async Task SavedBlockedAddressSetting_IsReadByTheRegisteredValidator_WithoutAnyPush()
    {
        var services = CreateServices();
        var resolvedHosts = new List<string>();
        services.AddSingleton<RemoteHttpUrlValidator.HostResolver>((host, _) =>
        {
            resolvedHosts.Add(host);
            return Task.FromResult<IPAddress[]>([IPAddress.Loopback]);
        });
        await using var provider = services.BuildServiceProvider();
        var writer = provider.GetRequiredService<ISavedSettingsWriter>();
        var validator = provider.GetRequiredService<RemoteHttpUrlValidator>();

        // 关闭时拒绝解析到回环地址的域名。
        await writer.ReplaceAsync(new LauncherSettings { AllowBlockedNetworkAddresses = false });
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => validator.ValidateAsync("https://example.invalid/file"));

        // 开启后校验在解析之前返回。
        await writer.ReplaceAsync(new LauncherSettings { AllowBlockedNetworkAddresses = true });
        var uri = await validator.ValidateAsync("https://example.invalid/file");

        Assert.Equal("example.invalid", uri.Host);
        Assert.Equal(["example.invalid"], resolvedHosts);
    }

    [Fact]
    public async Task CoreOnlyContainer_ReadsPersistedNetworkPreferencesFromSettingsJson_WithoutPresentation()
    {
        using var isolatedDir = TestDirectory.Create();
        var dataRoot = isolatedDir.DataRoot;
        using (var seeder = new LauncherSettingsService(dataRoot))
        {
            await seeder.SaveAsync(new LauncherSettings
            {
                EnableHttp2 = false,
                AllowBlockedNetworkAddresses = true
            });
        }

        var services = new ServiceCollection();
        services.AddLauncherCore(
            BuildInfo.Identity,
            dataRoot,
            LauncherProfiles.BlueArchiveJapan,
            LauncherProfiles.Cafe);
        services.AddSingleton<RemoteHttpUrlValidator.HostResolver>((_, _) =>
            Task.FromResult<IPAddress[]>([IPAddress.Loopback]));

        await using var provider = services.BuildServiceProvider();
        using var factory = provider.GetRequiredService<HttpClientFactory>();
        using var lease = await factory.CreateLeaseAsync(ProxyModes.Direct);
        var validator = provider.GetRequiredService<RemoteHttpUrlValidator>();
        var uri = await validator.ValidateAsync("https://example.invalid/file");

        Assert.Equal(HttpVersion.Version11, lease.Client.DefaultRequestVersion);
        Assert.Equal("example.invalid", uri.Host);
        Assert.NotNull(provider.GetRequiredService<ISavedSettingsWriter>());
    }

    /// <summary>
    /// 显式数据根必须贯穿整张对象图：登记项、闭包捕获的构造参数（日志、崩溃快照）都要落在
    /// 指定目录。只替换 DI 登记而漏掉闭包里的那个根，正是「测试写进真实用户数据目录」的成因。
    /// </summary>
    [Fact]
    public async Task AddLauncherServices_WhenDataRootIsExplicit_RoutesPersistentStateIntoIt()
    {
        var dataRoot = TestDataRoot.ForDirectory(tempDir.Sub(Guid.NewGuid().ToString("N")));
        var services = new ServiceCollection();
        services.AddLauncherServices(launcherDataRoot: dataRoot);
        await using var provider = services.BuildServiceProvider();

        Assert.Same(dataRoot, provider.GetRequiredService<LauncherDataRoot>());
        Assert.Equal(
            dataRoot.SettingsPath,
            provider.GetRequiredService<LauncherSettingsService>().SettingsPath);
        Assert.Equal(
            dataRoot.CrashReportsDirectory,
            provider.GetRequiredService<CrashReportStore>().PrimaryDirectory);
        Assert.StartsWith(
            dataRoot.Root,
            provider.GetRequiredService<UnifiedLogger>().LogFilePath,
            StringComparison.OrdinalIgnoreCase);
        // 图片缓存目录不对外暴露，改看行为：构造即创建的就是注入根下的那一个。
        provider.GetRequiredService<RemoteImageStore>();
        Assert.True(Directory.Exists(dataRoot.ImageCacheDirectory));

        await provider.GetRequiredService<DownloadCheckpointStore>().SaveAsync(new DownloadTaskState
        {
            Version = "1.0.0",
            Basis = "manifest.json",
            GamePath = dataRoot.Root,
            StartedAt = "2026-09-16T00:00:00.0000000+00:00"
        });
        await provider.GetRequiredService<INoticeStateStore>().SaveShownNoticeAsync("notice-hash");

        Assert.True(File.Exists(dataRoot.DownloadStatePath));
        Assert.True(File.Exists(dataRoot.NoticeStatePath));
    }

    /// <summary>
    /// 缺省仍按进程解析：生产路径的行为不因新增的可选参数而改变。
    /// </summary>
    [Fact]
    public void AddLauncherServices_WithoutAnExplicitRoot_ResolvesTheProcessRoot()
    {
        var services = new ServiceCollection();
        services.AddLauncherServices();
        using var provider = services.BuildServiceProvider();

        Assert.Equal(
            LauncherDataRoot.ForCurrentProcess(LauncherProfiles.Cafe.ProductName).Root,
            provider.GetRequiredService<LauncherDataRoot>().Root);
    }

    /// <summary>
    /// 宿主组合根必须最先解析 <see cref="LauncherPresentationSession"/>，由它拉入 UI 与 Core 依赖，
    /// 避免提前解析 Core 服务导致 Microsoft DI 逆序释放时先析构 Core 后析构表现层。
    /// </summary>
    [Fact]
    public void HostCompositionRoot_ResolvesPresentationSessionFirst()
    {
        var appSource = File.ReadAllText(TestRepository.FromRepositoryRoot("src/Cafe.Launcher/App.axaml.cs"));
        var buildIndex = appSource.IndexOf("BuildServiceProvider()", StringComparison.Ordinal);
        Assert.True(buildIndex >= 0, "App.axaml.cs no longer builds a ServiceProvider.");

        var afterBuild = appSource[buildIndex..];
        var match = System.Text.RegularExpressions.Regex.Match(
            afterBuild,
            @"GetRequiredService<(?<type>[^>]+)>\(\)");
        Assert.True(match.Success, "App.axaml.cs does not resolve any service from ServiceProvider.");
        Assert.Equal("LauncherPresentationSession", match.Groups["type"].Value.Trim());
    }

    /// <summary>
    /// 按生产入口先解析 <see cref="LauncherPresentationSession"/>，再按退出顺序先释放会话后释放容器时，
    /// 整张单例对象图可以无异常完成析构。
    /// </summary>
    [Fact]
    public async Task LauncherPresentationSession_ResolvesAndDisposesCleanlyWithContainer()
    {
        await using var provider = CreateServices().BuildServiceProvider();
        var session = provider.GetRequiredService<LauncherPresentationSession>();

        session.Dispose();
    }

    public void Dispose()
    {
        tempDir.Dispose();
    }

    private ServiceCollection CreateServices()
    {
        var services = new ServiceCollection();
        services.AddLauncherServices();
        services.AddSingleton(_ => new UnifiedLogger(Path.Combine(tempDir, "logs")));
        return services;
    }
}
