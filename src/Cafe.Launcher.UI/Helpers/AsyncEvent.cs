using System;
using System.Threading.Tasks;

namespace Cafe.Launcher.UI.Helpers;

/// <summary>按顺序调用异步多播委托，避免遗漏任何返回的任务。</summary>
internal static class AsyncEvent
{
    /// <summary>按订阅顺序依次等待所有处理程序执行完成。</summary>
    public static async Task InvokeSequentiallyAsync(Func<Task>? handlers)
    {
        if (handlers is null)
        {
            return;
        }

        foreach (Func<Task> handler in handlers.GetInvocationList())
        {
            await handler();
        }
    }

    /// <summary>按订阅顺序使用指定参数依次等待所有处理程序执行完成。</summary>
    public static async Task InvokeSequentiallyAsync<T>(Func<T, Task>? handlers, T argument)
    {
        if (handlers is null)
        {
            return;
        }

        foreach (Func<T, Task> handler in handlers.GetInvocationList())
        {
            await handler(argument);
        }
    }
}
