using Cafe.Launcher.Core;

namespace Cafe.Launcher.Constants;

/// <summary>
/// 构建期元数据：版本号、提交 SHA、构建时间与构建配置。
/// </summary>
public static class BuildInfo
{
    // BuildInfo 位于宿主程序集中，通过声明程序集解析构建标识，
    // 可避免在测试宿主（如 vstest）加载时误将测试宿主版本报告为启动器版本；
    // Core 侧消费方则由组合根注入该标识。
    public static readonly LauncherBuildIdentity Identity =
        LauncherBuildIdentity.FromAssembly(typeof(BuildInfo).Assembly);

    public static readonly string LauncherVersion = Identity.LauncherVersion;

    public static readonly string CommitSha = Identity.CommitSha;

    public static readonly string BuildTime = Identity.BuildTime;

    public static readonly string BuildConfiguration = Identity.BuildConfiguration;
}
