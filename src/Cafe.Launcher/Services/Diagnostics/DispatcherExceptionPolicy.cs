using System;

namespace Cafe.Launcher.Services.Diagnostics;

/// <summary>
/// 对到达 UI 调度器边界的异常进行分类。
/// </summary>
/// <remarks>
/// 取消属于控制流而非故障。释放 FreeDesktop 托盘图标会取消其 DBus 监听任务，
/// Avalonia 的 <c>async void</c> 监听器会在正常退出期间将产生的
/// <see cref="OperationCanceledException"/> 重新抛到 UI 调度器。
/// 将其视为崩溃会中断退出流程，因此仅记录日志而不按致命崩溃捕获。
/// </remarks>
internal static class DispatcherExceptionPolicy
{
    /// <summary>
    /// 判断调度器异常是否应按致命崩溃捕获：取消异常非致命，其余所有异常均视为致命。
    /// </summary>
    public static bool IsFatal(Exception exception) => exception is not OperationCanceledException;
}
