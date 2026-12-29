using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Core.Services.GameDownload;

/// <summary>
/// Collaborator cluster for one download/repair session, assembled once by the
/// download service and passed to <see cref="DownloadSession"/> and
/// <see cref="DownloadPlanPreparer"/> as a single object.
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
