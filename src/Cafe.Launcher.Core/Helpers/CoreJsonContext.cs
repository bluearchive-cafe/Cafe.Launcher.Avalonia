using System.Collections.Generic;
using System.Text.Json.Serialization;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Auth;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Core.Helpers;

[JsonSerializable(typeof(AuthorizationHeaderFactory.AuthorizationHead))]
[JsonSerializable(typeof(AuthorizationHeaderFactory.AuthorizationHeader))]
[JsonSerializable(typeof(RemoteManifest))]
[JsonSerializable(typeof(LauncherApiEnvelope<GameConfigResponse>), TypeInfoPropertyName = "GameConfigEnvelope")]
[JsonSerializable(typeof(LauncherApiEnvelope<BaseConfigResponse>), TypeInfoPropertyName = "BaseConfigEnvelope")]
[JsonSerializable(typeof(LauncherApiEnvelope<CdnConfigResponse>), TypeInfoPropertyName = "CdnConfigEnvelope")]
[JsonSerializable(typeof(LauncherApiEnvelope<OperationsResourceResponse>), TypeInfoPropertyName = "OperationsResourceEnvelope")]
[JsonSerializable(typeof(LauncherApiEnvelope<SocialMediaResourceResponse>), TypeInfoPropertyName = "SocialMediaResourceEnvelope")]
[JsonSerializable(typeof(LauncherApiEnvelope<InstallationConfigResponse>), TypeInfoPropertyName = "InstallationConfigEnvelope")]
[JsonSerializable(typeof(LauncherApiEnvelope<ManifestUrlResponse>), TypeInfoPropertyName = "ManifestUrlEnvelope")]
[JsonSerializable(typeof(List<LauncherReleaseResponse>))]
[JsonSerializable(typeof(LauncherReleaseNotesResponse))]
[JsonSerializable(typeof(List<LauncherUpdateService.GitHubRelease>))]
internal sealed partial class CoreJsonContext : JsonSerializerContext;

/// <summary>Yostar 官方协议文件（manifest.json 与 game-launcher-config.json），字段顺序与格式保持原样。</summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(System.Text.Json.Nodes.JsonObject))]
[JsonSerializable(typeof(LocalManifest))]
[JsonSerializable(typeof(GameLauncherConfig))]
internal sealed partial class CoreStorageJsonContext : JsonSerializerContext;

/// <summary>应用自管常规持久化 JSON（统一 camelCase 与缩进）。</summary>
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(GlobalSettingsDocument))]
[JsonSerializable(typeof(GameSettingsDocument))]
[JsonSerializable(typeof(DownloadTaskState))]
[JsonSerializable(typeof(NoticeStateService.ShownNoticesDocument))]
[JsonSerializable(typeof(SponsorPromptStateService.SponsorPromptStateDocument))]
[JsonSerializable(typeof(PrefixMetadataStore.PrefixMetadataDocument))]
[JsonSerializable(typeof(CompatibilityEnvironmentPrecheck.CompatibilityReportDocument))]
internal sealed partial class CoreCamelStorageJsonContext : JsonSerializerContext;

/// <summary>应用自管严格构造持久化 JSON（统一 camelCase、缩进与必需构造函数参数校验）。</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(ActivityStore.ActivityDocument))]
[JsonSerializable(typeof(PortablePreferences))]
internal sealed partial class CoreStrictStorageJsonContext : JsonSerializerContext;
