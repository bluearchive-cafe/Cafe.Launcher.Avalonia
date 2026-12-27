using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Composition;
using Microsoft.Extensions.DependencyInjection;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Auth;
using Cafe.Launcher.Core.Services.GameDownload;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Constants;

namespace Cafe.Launcher.Tests;

public sealed class AssemblySplitContractTests
{
    [Fact]
    public void CoreProject_DoesNotReferenceAvaloniaOrPresentationPackages()
    {
        var packages = IncludeValues(XDocument.Load(TestRepository.FromCoreRoot("Cafe.Launcher.Core.csproj")), "PackageReference");
        foreach (var forbidden in new[] { "Avalonia", "MarkView", "Material.Icons", "CommunityToolkit" })
        {
            Assert.DoesNotContain(packages, p => p.StartsWith(forbidden, StringComparison.Ordinal));
        }

        var coreSources = SourceFiles(TestRepository.CorePath).ToArray();
        Assert.DoesNotContain(coreSources, path => File.ReadAllText(path).Contains("using Avalonia", StringComparison.Ordinal));
        Assert.DoesNotContain(coreSources, path => File.ReadAllText(path).Contains("using CommunityToolkit", StringComparison.Ordinal));
    }

    [Fact]
    public void CoreSources_UseOnlyTheCoreNamespaces()
    {
        var offenders = SourceFiles(TestRepository.CorePath)
            .SelectMany(path => File.ReadAllLines(path)
                .Where(line => line.StartsWith("namespace Cafe.Launcher", StringComparison.Ordinal)
                    && !line.StartsWith("namespace Cafe.Launcher.Core", StringComparison.Ordinal))
                .Select(line => $"{Path.GetFileName(path)}: {line.Trim()}"))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void SettingsPersistenceAndDataRoot_AreOwnedByCore()
    {
        string[] movedFromHost =
        [
            "Services/LauncherDataRoot.cs", "Services/LauncherSettingsService.cs", "Services/RemoteHttpUrlValidator.cs",
            "Services/BestHttpCookieLibraryService.cs", "Services/RetryPolicy.cs", "Services/RemoteBodyReader.cs",
            "Services/ResponseBodyReader.cs", "Services/RemoteHttpRequestService.cs", "Services/RemoteHttpTransport.cs",
            "Services/PatchUrlGroupService.cs", "Services/LauncherApiClient.cs"
        ];
        string[] movedFromPresentation =
        [
            "Helpers/AtomicJsonFileStore.cs", "Models/LauncherApiContracts.cs",
            "Models/LauncherReleaseResponse.cs", "Helpers/HttpClientLease.cs"
        ];

        foreach (var relative in movedFromHost)
        {
            Assert.True(File.Exists(TestRepository.FromCoreRoot(relative)));
            Assert.False(File.Exists(TestRepository.FromHostRoot(relative)));
        }

        foreach (var relative in movedFromPresentation)
        {
            Assert.True(File.Exists(TestRepository.FromCoreRoot(relative)));
            Assert.False(File.Exists(TestRepository.FromPresentationRoot(relative)));
        }
    }

    [Fact]
    public void BuildIdentity_ReadsTheSuppliedHostAssembly()
    {
        var identity = LauncherBuildIdentity.FromAssembly(typeof(Constants.BuildInfo).Assembly);
        Assert.Equal(Constants.BuildInfo.LauncherVersion, identity.LauncherVersion);
        Assert.Equal(Constants.BuildInfo.CommitSha, identity.CommitSha);
        Assert.Equal(Constants.BuildInfo.BuildTime, identity.BuildTime);
    }

    [Fact]
    public void BuildIdentity_FromAnAssemblyWithoutHostMetadata_DegradesInsteadOfThrowing()
    {
        var identity = LauncherBuildIdentity.FromAssembly(typeof(LauncherBuildIdentity).Assembly);
        Assert.Equal("unknown", identity.CommitSha);
        Assert.Equal("", identity.BuildTime);
        Assert.False(string.IsNullOrWhiteSpace(identity.LauncherVersion));
    }

    [Fact]
    public void AddLauncherCore_IsIdempotent_SoRepeatedCompositionKeepsOneRegistrationPerService()
    {
        var services = new ServiceCollection();
        var identity = new LauncherBuildIdentity("1.2.3", "abc1234", "2026-09-27", "Debug");
        var dataRoot = new LauncherDataRoot(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));

        services.AddLauncherCore(identity, dataRoot, LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe);
        services.AddLauncherCore(identity, dataRoot, LauncherProfiles.BlueArchiveJapan, LauncherProfiles.Cafe);

        using var provider = services.BuildServiceProvider();
        Assert.Same(identity, provider.GetRequiredService<LauncherBuildIdentity>());
        Assert.Same(dataRoot, provider.GetRequiredService<LauncherDataRoot>());
        Type[] coreServices =
        [
            typeof(Crc64Service), typeof(LocalInstallationStateStore), typeof(AuthorizationHeaderFactory),
            typeof(RemoteHttpUrlValidator), typeof(IBestHttpCookieLibraryReader),
            typeof(PatchUrlGroupService), typeof(LauncherSettingsService)
        ];
        foreach (var type in coreServices) { Assert.NotNull(provider.GetRequiredService(type)); }
        Assert.Single(provider.GetServices<Crc64Service>());
        Assert.Single(provider.GetServices<LauncherSettingsService>());

        Type[] backendContracts =
        [
            typeof(IActivityStore), typeof(IBestHttpCookieLibraryReader), typeof(INoticeStateStore), typeof(ISystemAnimationSettingsProvider),
            typeof(IFileDownloadService), typeof(IDownloadTransportSource),
            typeof(IGameLaunchService), typeof(IGameUninstallService), typeof(IGameDownloadService), typeof(IGameShortcutService),
            typeof(Cafe.Launcher.Core.Services.GameRuntime.IProtonBuildDiscovery),
            typeof(Cafe.Launcher.Core.Services.GameRuntime.IGameProcessTracker),
            typeof(Cafe.Launcher.Core.Services.Diagnostics.IGraphicsInfoProbe)
        ];
        foreach (var contract in backendContracts)
        {
            var implementation = provider.GetRequiredService(contract);
            Assert.Same(implementation, provider.GetRequiredService(contract));
            Assert.False(implementation.GetType().IsPublic);
            Assert.Single(services, descriptor => descriptor.ServiceType == contract);
        }
    }

    [Fact]
    public void ProjectReferences_FollowTheOneWayAssemblyGraph()
    {
        var coreRefs = IncludeValues(XDocument.Load(TestRepository.FromCoreRoot("Cafe.Launcher.Core.csproj")), "ProjectReference");
        var uiRefs = IncludeValues(XDocument.Load(TestRepository.FromPresentationRoot("Cafe.Launcher.UI.csproj")), "ProjectReference");
        var hostRefs = IncludeValues(XDocument.Load(TestRepository.FromHostRoot("Cafe.Launcher.csproj")), "ProjectReference");

        Assert.Contains(coreRefs, r => r.EndsWith("Cafe.Launcher.Updater.Core\\Cafe.Launcher.Updater.Core.csproj", StringComparison.Ordinal));
        Assert.Contains(uiRefs, r => r.EndsWith("Cafe.Launcher.Core\\Cafe.Launcher.Core.csproj", StringComparison.Ordinal));
        Assert.Contains(hostRefs, r => r.EndsWith("Cafe.Launcher.UI\\Cafe.Launcher.UI.csproj", StringComparison.Ordinal));
        Assert.DoesNotContain(coreRefs, r => r.EndsWith("Cafe.Launcher.UI.csproj", StringComparison.Ordinal));
        Assert.DoesNotContain(coreRefs, r => r.EndsWith("Cafe.Launcher.csproj", StringComparison.Ordinal));
        Assert.DoesNotContain(uiRefs, r => r.EndsWith("Cafe.Launcher.csproj", StringComparison.Ordinal));
    }

    [Fact]
    public void ProductionAssemblies_GrantInternalsOnlyToTestAssemblies()
    {
        var friendNames = Directory.EnumerateFiles(TestRepository.FromRepositoryRoot("src"), "*.cs", SearchOption.AllDirectories)
            .SelectMany(p => MatchNames(File.ReadAllText(p), "InternalsVisibleTo\\(\\\"(?<name>[^\\\"]+)\\\"\\)"))
            .Concat(ProjectFilePaths().SelectMany(p => MatchNames(File.ReadAllText(p), "<InternalsVisibleTo[^>]*Include=\\\"(?<name>[^\\\"]+)\\\"")))
            .ToList();

        Assert.True(friendNames.Count >= 2, $"只扫到 {friendNames.Count} 条 friend 声明，本守卫已空转（声明形状变了而守卫没跟上）。");
        Assert.All(friendNames, name => Assert.EndsWith("Tests", name, StringComparison.Ordinal));
    }

    [Fact]
    public void CorePublicSurface_IsTheDeclaredSet()
    {
        // 宿主和 UI 共享的配置、模型、服务契约及工具。新增公开类型须说明跨程序集用途。
        string[] declared =
        [
            // Cafe.Launcher.Core
            "LauncherBuildIdentity",
            // Cafe.Launcher.Core.Composition
            "LauncherCoreServiceCollectionExtensions",
            // Cafe.Launcher.Core.Constants
            "LauncherAgreement", "LauncherConstants", "LauncherPaths", "LauncherProfiles",
            // Cafe.Launcher.Core.Helpers
            "AtomicJsonFileStore", "DirectoryDeletionPlan", "DirectoryDeletionProgress", "DirectoryDeletionResult",
            "DirectoryDeletionTarget", "DirectorySizeProbe", "DirectoryTreeDeleter", "DirectoryWriteProbe",
            "FileSizeFormatter", "GamePathValidator", "HttpClientLease", "PercentProgressGate", "StorageFailure",
            // Cafe.Launcher.Core.Models
            "ActivityData", "ActivityEntry", "AfterLaunchBehaviors", "AiHelpCustomerComplaint", "BackgroundFits", "BackgroundSources",
            "BaseConfigResponse", "BestHttpCookie", "BestHttpCookieLibrary", "CdnConfigResponse", "CloseBehaviors",
            "DownloadSpeedLimits", "DownloadStopReason", "GameConfigResponse", "GameDownloadResult",
            "GameLaunchResult", "GameLaunchTargetStatus", "GameLauncherConfig", "GameOperation",
            "GameOperationAdmission", "GameOperationAttempt", "GameOperationDecision", "GameOperationErrorCode",
            "GameOperationKind", "GameOperationProgress", "GameOperationStage", "GameOperationsRefreshMode",
            "GameProcessBlock", "GameRuntimeRunners", "GameRuntimeSettings", "GameShortcutResult",
            "GameWindowModes", "GameWindowSizeModes",
            "GameShortcutStatus", "GameUninstallResult", "InstallationConfigResponse", "LaunchCheckModes",
            "LauncherApiEnvelope`1", "LauncherLanguages", "LauncherProductProfile", "LauncherReleaseNotesResponse",
            "LauncherReleaseResponse", "LauncherRemoteState", "LauncherRuntimeState", "LauncherSettings",
            "LauncherStatusSnapshot", "LocalInstallationFile", "LocalInstallationState",
            "LocalInstallationStateCommit", "LocalInstallationStateKind", "LocalManifest", "LogLevels",
            "ManifestFile", "ManifestUrlResponse", "ManifestValidationResult", "ManifestValidationStatus",
            "MotionModes", "NeutralColorStrategies", "NewsListData", "NewsListEnvelope", "NewsRowItem",
            "NewsTypeItem", "NoticeDetailItem", "NoticeTypeItem", "OperationsBannerItem",
            "OperationsResourceResponse", "PatchUrlGroups", "PlayInterval", "PortablePreferences", "ProxyModes", "ReleaseFile", "RemoteManifest",
            "ResourcePanelUidSources", "SettingsModel", "SocialMediaResourceItem", "SocialMediaResourceResponse",
            "StatusDetailModes", "ThemeColorExtractionAlgorithms", "ThemeColorModes", "ThemeColorVariants",
            "ThemeModes", "UninstallFootprint", "UninstallProgress", "UninstallScope", "UninstallStage",
            "UpdateChannels", "YostarGameProfile",
            // Cafe.Launcher.Core.Services
            "DiskSpaceCheckResult", "DownloadOutcome", "DownloadOutcomeKind", "FileDownloadOperationControl",
            "FileDownloadRequest", "GameOperationStopIntent", "IActivityStore", "IBestHttpCookieLibraryReader", "ICrc64Service",
            "IDiskSpaceService", "IDownloadTransport", "IDownloadTransportSource", "IFileDownloadService",
            "IGameInstallationPath", "ILauncherSelfUpdateService", "ILauncherSettingsService",
            "ILauncherStatusSnapshotService", "ILauncherUpdateService", "ILocalInstallationStateStore",
            "INoticeStateStore", "IRemoteHttpTransport", "IRemoteImageStore", "ISavedSettingsObserver",
            "ISavedSettingsWriter", "ISystemAnimationSettingsProvider", "LauncherDataRoot",
            "LauncherUpdateCheckResult", "RemoteBody", "RemoteHttpRequestService", "RemoteRequestOptions",
            "RemoteRetryScope", "ShellFolderOpener",
            // Cafe.Launcher.Core.Services.Diagnostics
            "CrashOrigin", "CrashOriginExtensions", "ExportWindow", "GraphicsInfo", "IGraphicsInfoProbe",
            "ILauncherDiagnostics", "LauncherLog", "LinuxProcessSnapshot", "LogEntryReader", "LogEntrySeverity",
            "LogExportOptions", "LogExportRangePreset", "LogRecord", "UnifiedLogger",
            // Cafe.Launcher.Core.Services.GameDownload
            "IGameDownloadService", "InstallDirectoryContent",
            // Cafe.Launcher.Core.Services.GameRuntime
            "BoundedProcessScan", "CompatibilityFindingCode", "GameCompatibilityPaths", "GameEnvironmentFailure",
            "GameLaunchExitInfo", "GameLaunchRequest", "GameProcess", "GameProcessNames",
            "GameProcessTerminationResult", "GameProcessTerminationStatus", "GameRunnerAvailability",
            "GameRunnerAvailabilityStatus", "GameRunnerDefinition", "GameRuntimeConfiguration",
            "GameRuntimeDiagnosticSnapshot", "GameRuntimeEnvironmentStyle", "GameRuntimeLaunchFailure",
            "GameRuntimeLaunchResult", "GameRuntimeStatusEntry", "GameShortcutDisplayNames", "IGameLaunchService",
            "IGameProcessTracker", "IGameRuntime", "IGameShortcutService", "IGameUninstallService",
            "IGameWindowStateService",
            "IProcessLauncher", "IProtonBuildDiscovery", "LinuxProcessScanner", "ProcessService", "ProtonBuild",
            "RunningGameQuery", "RuntimeProbeFailureKind", "RuntimeProbeResult", "UnixGameProcessQuery",
            "UnixProcessMatch", "UnixProcessMatchSignal", "UnixProcessRecord",
            // Cafe.Launcher.Core.Services.Update
            "ILauncherUpdateApplier", "ILauncherUpdateHostInfoProvider", "LauncherSelfUpdateFailureKind",
            "LauncherSelfUpdatePreparation", "LauncherSelfUpdatePreparationStatus", "LauncherUpdateDownloadResult",
            "LauncherUpdateDownloadStatus", "LauncherUpdateHostInfo", "LauncherUpdateInAppAvailability",
            "LauncherUpdateProgress", "LauncherUpdateTarget"
        ];
        // 只约束顶层类型。直接检查程序集，覆盖 Models、接口、枚举和记录结构体。
        var actual = typeof(LauncherBuildIdentity).Assembly.GetExportedTypes()
            .Where(type => type.IsPublic)
            .Select(type => type.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(declared.Order(StringComparer.Ordinal).ToArray(), actual);
    }

    [Fact]
    public void PresentationPublicSurface_IsTheDeclaredSet()
    {
        string[] declared =
        [
            "CrashReport", "CrashReportBootstrap", "CrashReportStore", "CrashReportWindow",
            "FatalCrashService", "ICrashReporterLauncher",
            "LauncherPresentationServiceRegistrations", "LauncherPresentationSession",
            "BannerCarouselTransition", "LocalizationKeys", "LocalizationService", "LocalizedTextCatalog",
            "LocalizationFailureEventArgs", "LanguageFontFamilyService", "SystemCultureSnapshot",
            "CriticalErrorInfo", "ErrorHandlingOptions",
            "LanguageOption", "ModalKind", "SelectableOption",
            "ToastDuration", "ToastSeverity"
        ];
        var actual = FindDeclaredNames(
            SourceFiles(TestRepository.PresentationPath),
            @"^public\s+(?:(?:sealed|abstract|static|partial|readonly|unsafe)\s+)*(?:class|record|interface|enum|struct)\s+(?<name>\w+)");

        Assert.True(actual.Length >= 20, $"只扫到 {actual.Length} 个表现层公开类型，本守卫已空转（目录或正则约定变了）。");
        Assert.Equal(declared.OrderBy(n => n, StringComparer.Ordinal).ToArray(), actual);
    }

    [Theory]
    [InlineData("tests/Cafe.Launcher.Tests", "Parallelization")]
    [InlineData("tests/Cafe.Launcher.HeadlessTests", "CollectionBehavior")]
    public void TestProjects_DeclareTheAssemblyParallelizationFormTheirXunitMajorSupports(string projectDirectory, string expectedAttribute)
    {
        var projectFile = $"{projectDirectory}/{Path.GetFileName(projectDirectory)}.csproj";
        var reference = XDocument.Load(TestRepository.FromRepositoryRoot(projectFile))
            .Descendants("PackageReference").Single(e => e.Attribute("Include")?.Value == "xunit.v3.mtp-v2");
        var xunitVersion = reference.Attribute("VersionOverride")?.Value
            ?? reference.Attribute("Version")?.Value
            ?? XDocument.Load(TestRepository.FromRepositoryRoot("Directory.Packages.props"))
                .Descendants("PackageVersion").Single(e => e.Attribute("Include")?.Value == "xunit.v3.mtp-v2")
                .Attribute("Version")?.Value;

        Assert.True(xunitVersion is not null, $"{projectFile} 与 Directory.Packages.props 都读不到 xunit.v3.mtp-v2 的版本：本守卫无法判定 xUnit 主版本。");

        var major = int.Parse(xunitVersion!.Split('.')[0], CultureInfo.InvariantCulture);
        var assemblyInfo = File.ReadAllText(TestRepository.FromRepositoryRoot($"{projectDirectory}/AssemblyInfo.cs"));
        var expected = major >= 4 ? "Parallelization" : "CollectionBehavior";
        var obsoleteForm = expectedAttribute == "Parallelization" ? "CollectionBehavior" : "Parallelization";

        Assert.Equal(expectedAttribute, expected);
        Assert.Contains($"assembly: {expectedAttribute}(", assemblyInfo, StringComparison.Ordinal);
        Assert.DoesNotContain($"assembly: {obsoleteForm}(", assemblyInfo, StringComparison.Ordinal);
    }

    [Fact]
    public void Projects_ResolveCoreNamespacesWithExplicitUsings()
    {
        string[] projects =
        [
            "src/Cafe.Launcher/Cafe.Launcher.csproj", "src/Cafe.Launcher.UI/Cafe.Launcher.UI.csproj",
            "tests/Cafe.Launcher.Tests/Cafe.Launcher.Tests.csproj", "tests/Cafe.Launcher.HeadlessTests/Cafe.Launcher.HeadlessTests.csproj"
        ];
        var offenders = projects.Where(rel => File.ReadAllText(TestRepository.FromRepositoryRoot(rel))
            .Contains("<Using Include=\"Cafe.Launcher.Core", StringComparison.Ordinal)).ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void CompositionRoot_RegistersCoreFirstAndOnlyOnce()
    {
        var hostSource = File.ReadAllText(TestRepository.FromHostRoot("App.axaml.cs"));
        var compositionRoot = TestRepository.FromHostRoot("Composition/ServiceConfiguration.cs");
        var rootSource = File.ReadAllText(compositionRoot);

        var coreRegistration = rootSource.IndexOf("services.AddLauncherCore(", StringComparison.Ordinal);
        var firstSingleton = rootSource.IndexOf("services.AddSingleton", StringComparison.Ordinal);
        var presentationCall = rootSource.IndexOf("services.AddLauncherPresentationServices(", StringComparison.Ordinal);

        Assert.True(coreRegistration >= 0, "组合根必须先调用 AddLauncherCore。");
        Assert.True(firstSingleton < 0 || firstSingleton > coreRegistration, "组合根应先登记 Core，再登记表现层服务。");
        Assert.True(hostSource.Contains("AddLauncherServices", StringComparison.Ordinal), "宿主必须调用组合根 AddLauncherServices。");
        Assert.False(hostSource.Contains("AddLauncherPresentation", StringComparison.Ordinal), "宿主不得直接登记表现层：表现层登记属于组合根。");
        Assert.True(presentationCall > coreRegistration, "表现层必须在 Core 之后注册。");

        var callSites = new[] { TestRepository.HostPath, TestRepository.CorePath, TestRepository.PresentationPath }
            .SelectMany(SourceFiles)
            .Where(path => File.ReadAllText(path).Contains(".AddLauncherCore(", StringComparison.Ordinal))
            .Select(Path.GetFullPath)
            .ToArray();
        Assert.Equal([Path.GetFullPath(compositionRoot)], callSites);
    }

    private static IEnumerable<string> SourceFiles(string root) =>
        Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Where(path => !IsBuildOutput(path));

    private static string[] IncludeValues(XDocument project, string elementName) =>
        project.Descendants(elementName).Select(e => e.Attribute("Include")?.Value).OfType<string>().ToArray();

    private static IEnumerable<string> MatchNames(string text, string pattern) =>
        Regex.Matches(text, pattern).Select(m => m.Groups["name"].Value);

    private static string[] FindDeclaredNames(IEnumerable<string> files, string pattern) =>
        files.SelectMany(File.ReadAllLines)
            .Select(line => Regex.Match(line, pattern))
            .Where(m => m.Success)
            .Select(m => m.Groups["name"].Value)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

    private static IEnumerable<string> ProjectFilePaths() =>
        new[] { "src", "tests" }.Select(TestRepository.FromRepositoryRoot)
            .SelectMany(root => Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(TestRepository.Root, "*.props"))
            .Concat(Directory.EnumerateFiles(TestRepository.Root, "*.targets"))
            .Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                || p.EndsWith(".props", StringComparison.OrdinalIgnoreCase)
                || p.EndsWith(".targets", StringComparison.OrdinalIgnoreCase))
            .Where(p => !IsBuildOutput(p))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    private static bool IsBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
        || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
}
