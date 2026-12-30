namespace Cafe.Launcher.Core.Services.Update;

/// <summary>提供当前宿主环境信息，供更新包选择器判定适用目标。</summary>
internal interface ILauncherUpdateHostInfoProvider
{
    LauncherUpdateHostInfo GetHostInfo();
}
