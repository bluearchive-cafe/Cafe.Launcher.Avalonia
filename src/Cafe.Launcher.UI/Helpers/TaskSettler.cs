using System;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.UI.Helpers;

/// <summary>
/// 有界「等到稳定」辅助类：快照当前在飞任务并等待它；等待期间若槽里换了新的一次
/// （引用变化）则继续等，直到引用稳定或预算耗尽。两个设置侧「保存前等预览/取色落定」
/// 的循环此前各持一份同构实现，收拢到这里。null 视为没有在飞任务，立即返回。
/// </summary>
internal static class TaskSettler
{
    /// <summary>
    /// 等待 <paramref name="current"/> 返回的任务完成且不再被新任务替换，
    /// 或在 <paramref name="budget"/> 超时后返回（由调用方按当前状态继续执行）。
    /// </summary>
    public static async Task WaitAsync(Func<Task?> current, TimeSpan budget)
    {
        using var settleBudget = new CancellationTokenSource(budget);
        while (true)
        {
            var pending = current();
            if (pending is null)
            {
                return;
            }

            try
            {
                await pending.WaitAsync(settleBudget.Token);
            }
            catch (OperationCanceledException) when (settleBudget.IsCancellationRequested)
            {
                return;
            }

            if (ReferenceEquals(pending, current()))
            {
                return;
            }
        }
    }
}
