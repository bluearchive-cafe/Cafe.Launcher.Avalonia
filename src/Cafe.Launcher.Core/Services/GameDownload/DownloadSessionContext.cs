using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Core.Services.GameDownload;

/// <summary>
/// 单次下载或修复会话的协作者集合，由下载服务统一装配后作为单一对象传递给
/// <see cref="DownloadSession"/> 与 <see cref="DownloadPlanPreparer"/>。
/// </summary>
internal sealed record DownloadSessionContext(
    YostarGameProfile GameProfile,
    LauncherApiClient ApiClient,
    RemoteManifestService RemoteManifestService,
    IFileDownloadService FileDownloadService,
    IDownloadTransportSource TransportSource,
    ICrc64Service Crc64Service,
    ILocalInstallationStateStore LocalInstallationStateStore,
    ILauncherSettingsService SettingsService,
    DiskSpaceService DiskSpaceService,
    DownloadCheckpointStore CheckpointStore,
    IGameInstallationPath InstallationPath,
    IGameProcessTracker GameProcessTracker,
    ILauncherDiagnostics Diagnostics);
