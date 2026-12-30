using Microsoft.Extensions.DependencyInjection;
using Cafe.Launcher.Core.Composition;
using Cafe.Launcher.Core.Constants;
using Cafe.Launcher.Constants;
using Cafe.Launcher.UI.Composition;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;

namespace Cafe.Launcher.Composition;

/// <summary>
/// 宿主的服务登记入口：解析数据根、登记 Core，然后把表现层
/// 整体交给 UI 程序集（<c>AddLauncherPresentationServices</c>）。
/// 宿主不再逐个命名表现层类型。
/// </summary>
public static class ServiceConfiguration
{
    /// <summary>
    /// 注册全部启动器服务。
    /// </summary>
    /// <param name="services">要注册服务的 DI 服务集合。</param>
    /// <param name="existingLogger">可选的 pre-DI 阶段已创建的 <see cref="UnifiedLogger"/>，传入后供容器复用以共享同一日志管道。</param>
    /// <param name="launcherDataRoot">
    /// 显式数据根：缺省时按进程解析（生产路径）。测试可传入隔离目录，使整张对象图——包括 DI 登记项与
    /// 闭包中捕获的依赖（日志、崩溃快照、设置、下载检查点）——都落在同一个隔离目录里；
    /// 只替换 DI 登记项而漏掉闭包，会让测试写进真实用户数据目录。
    /// </param>
    /// <returns>配置完成后的 <see cref="IServiceCollection"/>。</returns>
    public static IServiceCollection AddLauncherServices(
        this IServiceCollection services,
        UnifiedLogger? existingLogger = null,
        LauncherDataRoot? launcherDataRoot = null)
    {
        // 进程根在这里解析一次，其余登记项与所有消费方共用这一个实例——
        // 「数据放哪」不再是各模块各自读一次的进程级静态。产品身份由档案提供：
        // pre-DI 阶段没有容器，产品名必须在调用点写出来。
        var gameProfile = LauncherProfiles.BlueArchiveJapan;
        var dataRoot = launcherDataRoot is null
            ? LauncherDataRoot.ForCurrentProcess(LauncherProfiles.Cafe.ProductName, gameProfile.RuntimeId)
            : launcherDataRoot.ForGame(gameProfile.RuntimeId);
        var buildIdentity = BuildInfo.Identity;

        // 登记 Core 服务时将游戏与产品档案交给容器，
        // 因此「这是哪款游戏、哪个产品」是本组合根的一个决定，而不是散布在类型里的常量。
        services.AddLauncherCore(
            buildIdentity,
            dataRoot,
            gameProfile,
            LauncherProfiles.Cafe);

        // 表现层整体登记（含生命周期门面 LauncherPresentationSession），参数只传宿主才知道的值。
        services.AddLauncherPresentationServices(
            dataRoot,
            buildIdentity,
            existingLogger);

        return services;
    }
}
