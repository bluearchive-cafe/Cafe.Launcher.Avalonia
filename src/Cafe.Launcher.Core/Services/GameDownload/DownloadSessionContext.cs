using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Core.Services.GameDownload;

/// <summary>远端协议、清单与传输依赖聚合。</summary>
internal sealed record DownloadRemoteDependencies(
    YostarGameProfile GameProfile,
    LauncherApiClient ApiClient,
    RemoteManifestService RemoteManifestService,
    IFileDownloadService FileDownloadService,
    IDownloadTransportSource TransportSource);

/// <summary>本地安装状态、设置、校验、空间与检查点依赖聚合。</summary>
internal sealed record DownloadStorageDependencies(
    ICrc64Service Crc64Service,
    ILocalInstallationStateStore LocalInstallationStateStore,
    ILauncherSettingsService SettingsService,
    IDiskSpaceService DiskSpaceService,
    DownloadCheckpointStore CheckpointStore);

/// <summary>游戏路径、进程跟踪与诊断依赖聚合。</summary>
internal sealed record DownloadRuntimeDependencies(
    IGameInstallationPath InstallationPath,
    IGameProcessTracker GameProcessTracker,
    ILauncherDiagnostics Diagnostics);

/// <summary>
/// Collaborator cluster for one download/repair session, assembled once by the
/// download service and passed to <see cref="DownloadSession"/> and
/// <see cref="DownloadPlanPreparer"/> as a single object.
/// </summary>
internal sealed record DownloadSessionContext(
    DownloadRemoteDependencies Remote,
    DownloadStorageDependencies Storage,
    DownloadRuntimeDependencies Runtime)
{
    public YostarGameProfile GameProfile => Remote.GameProfile;
    public LauncherApiClient ApiClient => Remote.ApiClient;
    public RemoteManifestService RemoteManifestService => Remote.RemoteManifestService;
    public IFileDownloadService FileDownloadService => Remote.FileDownloadService;
    public IDownloadTransportSource TransportSource => Remote.TransportSource;
    public ICrc64Service Crc64Service => Storage.Crc64Service;
    public ILocalInstallationStateStore LocalInstallationStateStore => Storage.LocalInstallationStateStore;
    public ILauncherSettingsService SettingsService => Storage.SettingsService;
    public IDiskSpaceService DiskSpaceService => Storage.DiskSpaceService;
    public DownloadCheckpointStore CheckpointStore => Storage.CheckpointStore;
    public IGameInstallationPath InstallationPath => Runtime.InstallationPath;
    public IGameProcessTracker GameProcessTracker => Runtime.GameProcessTracker;
    public ILauncherDiagnostics Diagnostics => Runtime.Diagnostics;
}
