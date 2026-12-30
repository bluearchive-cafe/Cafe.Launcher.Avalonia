using System.Threading;

namespace Cafe.Launcher.Core.Helpers;

/// <summary>
/// 按文件上报的百分比回调门控：仅在整数百分比实际变化时才向消费方投递。
/// 校验、差异比对与卸载阶段原本会为清单中的每个文件触发一次回调——完整安装时相当于
/// 数千次 UI 线程派发（每次都伴随多项可观察属性写入与本地化字符串格式化），这与字节流
/// 下载阶段由 <c>DownloadProgressAccumulator</c> 用时间门控解决的回调洪泛问题相同。
/// 百分比门控适合这些阶段：它们上报由阶段计数器算出的 0-100 百分比，重复值会被抑制，
/// 而阶段重启导致的百分比回落属于值变化，同样会被投递。显式阶段事件（阶段切换、修复确认）
/// 会刻意绕过门控，并以此保证阶段的 0% 能送达消费方：串行消费方的首次回调为 0，而并行
/// 消费方（<see cref="ShouldDeliverMonotonic"/>）可能会丢弃晚于更高百分比到达的 0，因此
/// 消费方不应假定 0 一定最先到达。本类型线程安全：安装校验阶段会从并行工作线程上报。
/// </summary>
internal sealed class PercentProgressGate
{
    private int lastReported = -1;

    /// <summary>判断 <paramref name="percent"/> 是否与上次已投递的值不同。</summary>
    public bool ShouldDeliver(int percent) => Interlocked.Exchange(ref lastReported, percent) != percent;

    /// <summary>
    /// 并行调用方的门控：只投递比上次更大的值。
    /// </summary>
    /// <remarks>
    /// 在并发上报下，「值变化即投递」无法保证回调到达顺序单调，落后的回调会把已经走过的
    /// 百分比桶再报一遍，导致进度条回跳并破坏「每个桶只报一次」的约定。并行校验路径的
    /// 百分比由「已完成数 ÷ 总数」算出，同一轮内只增不减，因此收紧为单调递增没有语义损失；
    /// 需要折返重报的调用方（如阶段重启）请使用 <see cref="ShouldDeliver"/>。
    /// </remarks>
    public bool ShouldDeliverMonotonic(int percent)
    {
        while (true)
        {
            var previous = Volatile.Read(ref lastReported);
            if (percent <= previous)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref lastReported, percent, previous) == previous)
            {
                return true;
            }
        }
    }
}
