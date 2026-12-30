using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.UI.Helpers;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// 呈现层编排所依赖的平台副作用集合。测试通过替换这些委托而非替换 ViewModel 注册，
/// 从而确保生产构造装配路径同样得到验证。
/// </summary>
internal sealed record PresentationEnvironment
{
    public Func<DateTime> GetLocalNow { get; init; } = static () => DateTime.Now;

    public Func<Action, Task> InvokeOnUiAsync { get; init; } =
        async action => await Dispatcher.UIThread.InvokeAsync(action);

    public Func<TimeSpan, CancellationToken, Task> DelayAsync { get; init; } = Task.Delay;

    public Func<TimeSpan, CancellationToken, Task> DelayUntilDateCheckAsync { get; init; } = Task.Delay;

    public Func<TimeSpan, Task> DelayBeforeWindowActionAsync { get; init; } = delay => Task.Delay(delay);

    /// <summary>创建由远端内容 ViewModel 持有的轮播定时器。</summary>
    public Func<ICarouselTimer> CreateCarouselTimer { get; init; } = static () => new DispatcherCarouselTimer();

    public Action<string?> OpenExternalUrl { get; init; } = ExternalLinkService.Open;

    public Action<string> OpenDirectory { get; init; } =
        static path => ShellFolderOpener.OpenInFileManager(path);
}
