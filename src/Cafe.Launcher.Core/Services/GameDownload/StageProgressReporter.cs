using Cafe.Launcher.Core.Helpers;
using System;

namespace Cafe.Launcher.Core.Services.GameDownload;

/// <summary>
/// 逐文件阶段的百分比回报器，将百分比门控（<see cref="PercentProgressGate"/>）与门控判据选择收拢在一处，
/// 避免各逐文件阶段各自重复封装。
/// 默认判据为「值变化即投递」，以保留阶段折返重报语义（首值 0 由显式阶段发射保证）；
/// 并行工作线程回报的阶段可将构造参数 <c>monotonic</c> 设为 <see langword="true"/> 以采用单调判据
/// （判据差异原因见 <see cref="PercentProgressGate.ShouldDeliverMonotonic"/>）。
/// </summary>
internal sealed class StageProgressReporter
{
    private readonly PercentProgressGate gate = new();
    private readonly Action<int> report;

    /// <summary>初始化百分比回报器，适用于进度快照由上游组装的调用方。</summary>
    public StageProgressReporter(Action<int> sink, bool monotonic = false)
    {
        report = percent =>
        {
            if (monotonic ? gate.ShouldDeliverMonotonic(percent) : gate.ShouldDeliver(percent))
            {
                sink(percent);
            }
        };
    }

    /// <summary>百分比消费回调：按门控规则过滤并转发单次逐文件百分比上报。</summary>
    public Action<int> Report => report;

    /// <summary>逐文件百分比。存量调用都不以空清单进循环，这里的守卫只防后来者。</summary>
    internal static int Percent(int completed, int total) =>
        total > 0 ? (int)Math.Round(completed * 100d / total) : 100;
}
