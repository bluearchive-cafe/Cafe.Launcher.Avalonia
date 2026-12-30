using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Helpers;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Services;

namespace Cafe.Launcher.Services;

/// <summary>
/// 跨进程单向信号，用于第二个启动器实例与正在运行的第一个实例通信
/// （单实例所有权由 <see cref="CrossProcessLaunchBridge"/> 持有）：
/// 转发 <c>--launch-game</c> 请求、以及唤起显示窗口信号（由
/// <see cref="CrossProcessLaunchBridge"/> 分别以两个端点持有）。
/// Windows 使用命名 AutoReset <see cref="EventWaitHandle"/>（Win32 内核对象）；
/// Unix 上 .NET 不提供命名事件（带 name 的 EventWaitHandle 直接抛出
/// <see cref="PlatformNotSupportedException"/>），因此以本机 Unix 域套接字实现同一契约：
/// 第一个实例持有监听端点，后续实例连接后写入一个字节即完成一次“设置信号”。
/// </summary>
internal sealed class CrossProcessLaunchSignal : IDisposable
{
    /// <summary>绑定失败后重试的间隔（毫秒）。</summary>
    private const int PollIntervalMilliseconds = 25;

    /// <summary>
    /// “旧进程仍在监听”或“套接字资源不可用”时的绑定等待上限（毫秒），
    /// 超过后放弃绑定并降级为不可转发（不影响本进程其余功能）。
    /// </summary>
    private const int BindWaitTimeoutMilliseconds = 2000;

    /// <summary>
    /// 单实例所有权判定中「存活监听者」的等待上限（毫秒）：只为了跨越旧实例正在
    /// 退场的重启竞态窗口。正常二次启动会在窗口到期后立即判负并转发，
    /// 因此这个值必须小到不被用户察觉（命名互斥量的判定是即时的，Windows 仍如此）。
    /// </summary>
    private const int ExclusiveBindWaitMilliseconds = 300;

    /// <summary>发起转发的进程等待监听端点出现的重试次数与间隔（毫秒）。</summary>
    private const int RaiseRetryAttempts = 6;
    private const int RaiseRetryIntervalMilliseconds = 25;

    /// <summary>
    /// 接收循环退出后释放端点前的等待上限（毫秒）。等待发生在 <see cref="Dispose"/>
    /// 排到线程池的收尾里，不阻塞调用线程。
    /// </summary>
    private const int AcceptLoopShutdownWaitMilliseconds = 300;

    private static readonly byte SignalByte = 1;

    private readonly string signalName;
    private readonly string? socketDirectory;
    private readonly int bindWaitTimeoutMilliseconds;
    private readonly EventWaitHandle? windowsEvent;
    private AutoResetEvent? unixPending;
    private Socket? unixListener;
    private string? boundSocketPath;
    private readonly CancellationTokenSource shutdownCts = new();
    private Task? acceptLoop;
    private bool disposed;

    private CrossProcessLaunchSignal(
        string signalName,
        string? socketDirectory,
        int bindWaitTimeoutMilliseconds = BindWaitTimeoutMilliseconds)
    {
        this.signalName = signalName;
        this.bindWaitTimeoutMilliseconds = bindWaitTimeoutMilliseconds;
        if (socketDirectory is null)
        {
            // create-or-open：第二个实例在第一个实例已建好事件时会打开同一个内核对象，
            // 因此“先建事件、后抢互斥量”的顺序保证转发请求总能命中一个监听端点。
            windowsEvent = new EventWaitHandle(false, EventResetMode.AutoReset, signalName);
        }
        else
        {
            this.socketDirectory = socketDirectory;
        }
    }

    /// <summary>
    /// 创建第一个实例的监听端点，必须在拿到单实例互斥量之前调用：
    /// Windows 上这保证命名事件先于互斥量存在，转发永不落空；
    /// Unix 上只解析套接字路径，实际绑定由互斥量获胜者调用 <see cref="EnsureBound"/>。
    /// </summary>
    internal static CrossProcessLaunchSignal Listen(string signalName, LauncherDataRoot dataRoot)
    {
        ArgumentNullException.ThrowIfNull(dataRoot);
        return OperatingSystem.IsWindows()
            ? new CrossProcessLaunchSignal(signalName, socketDirectory: null)
            : new CrossProcessLaunchSignal(signalName, dataRoot.Root);
    }

    /// <summary>
    /// 测试缝：始终使用 Unix 域套接字传输（Windows 10 及以上同样支持 AF_UNIX，
    /// 因此这套套接字协议可以在 CI 上验证）。
    /// </summary>
    internal static CrossProcessLaunchSignal ListenAt(string signalName, string socketDirectory) =>
        new CrossProcessLaunchSignal(signalName, socketDirectory);

    /// <summary>
    /// 测试缝：允许指定较短的绑定等待上限，快速验证不可绑定路径下的超时退出路径。
    /// </summary>
    internal static CrossProcessLaunchSignal ListenAt(
        string signalName,
        string socketDirectory,
        int bindWaitTimeoutMilliseconds) =>
        new CrossProcessLaunchSignal(signalName, socketDirectory, bindWaitTimeoutMilliseconds);

    /// <summary>
    /// Windows 上是无操作（命名事件已随 <see cref="Listen"/> 创建）；
    /// Unix 上绑定本机套接字并启动接收循环，只应由互斥量获胜者调用。
    /// 与上一个进程退场的竞态（以及崩溃残留的陈旧套接字文件）通过“活性探测 + 短暂重试”收敛，
    /// 没有任何一个存活进程会被误删套接字。
    /// </summary>
    internal void EnsureBound()
    {
        if (disposed || socketDirectory is null || unixListener is not null)
        {
            return;
        }

        try
        {
            BindUnixSocket(GetSocketFilePath(socketDirectory, signalName));
        }
        catch (Exception ex)
        {
            // 绑定失败不应影响启动器主流程（仅失去 --launch-game 转发能力）。
            LauncherLog.LogSync(LogEntrySeverity.Warn, "CrossProcess", $"bind failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 争夺单实例所有权（仅 Unix 套接字传输有实义，Windows 由命名互斥量承担、未释放时返回 <c>true</c>）：
    /// 内核原子的 <c>bind</c> 即胜负判定——绑定成功返回 <c>true</c> 并保持监听直至 <see cref="Dispose"/>；
    /// 截止时间内套接字上始终有存活监听者则返回 <c>false</c>（另一个实例在运行）。
    /// 崩溃残留的陈旧套接字文件被删除后重绑，因此进程死亡不会永久堵死锁。
    /// 与 <see cref="EnsureBound"/> 的降级语义不同：单实例门禁必须给出明确胜负，
    /// 仅当套接字路径本身不可用（数据根所在文件系统不支持等）时才放行并记录警告——
    /// 文件系统问题不应阻止用户启动应用。
    /// </summary>
    internal bool TryBindExclusive()
    {
        if (windowsEvent is not null || socketDirectory is null || disposed)
        {
            return !disposed;
        }

        if (unixListener is not null)
        {
            return true;
        }

        try
        {
            return TryBindExclusively(GetSocketFilePath(socketDirectory, signalName));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            // AF_UNIX 的字节长度限制或文件系统不可用/无权限：均按路径不可用降级，不阻止用户启动。
            LauncherLog.LogSync(LogEntrySeverity.Warn, "CrossProcess",
                $"single-instance lock socket is unusable; starting without single-instance enforcement: {ex.Message}");
            return true;
        }
    }

    private enum UnixBindOutcome
    {
        Bound,
        LiveListener,
        TimedOut
    }

    /// <summary>在截止时间前完成绑定争夺；存活监听者坚持到期即判负。</summary>
    private bool TryBindExclusively(string socketPath)
    {
        var outcome = TryBindUnixSocketWithRetry(
            socketPath,
            ExclusiveBindWaitMilliseconds,
            bindWaitTimeoutMilliseconds);
        if (outcome == UnixBindOutcome.Bound)
        {
            return true;
        }

        if (outcome == UnixBindOutcome.LiveListener)
        {
            return false;
        }

        LauncherLog.LogSync(LogEntrySeverity.Warn, "CrossProcess",
            $"single-instance lock socket '{socketPath}' is unusable; starting without single-instance enforcement.");
        return true;
    }

    /// <summary>
    /// 在截止时间前完成绑定——可重试以跨越旧进程退场与残留套接字文件两种状态。
    /// </summary>
    private void BindUnixSocket(string socketPath)
    {
        var outcome = TryBindUnixSocketWithRetry(
            socketPath,
            bindWaitTimeoutMilliseconds,
            bindWaitTimeoutMilliseconds);
        if (outcome == UnixBindOutcome.Bound)
        {
            return;
        }

        LauncherLog.LogSync(LogEntrySeverity.Warn, "CrossProcess", $"could not bind Unix socket '{socketPath}' in time; --launch-game forwarding is unavailable for this process.");
    }

    private UnixBindOutcome TryBindUnixSocketWithRetry(
        string socketPath,
        int liveListenerWaitMilliseconds,
        int staleRetryWaitMilliseconds)
    {
        Directory.CreateDirectory(socketDirectory!);
        var now = Environment.TickCount64;
        var listenerDeadline = now + liveListenerWaitMilliseconds;
        var retryDeadline = now + staleRetryWaitMilliseconds;
        while (true)
        {
            if (TryBind(socketPath) is { } socket)
            {
                unixListener = socket;
                boundSocketPath = socketPath;
                unixPending = new AutoResetEvent(false);
                acceptLoop = Task.Run(AcceptLoop);
                return UnixBindOutcome.Bound;
            }

            if (IsLiveListener(socketPath))
            {
                // 有存活监听者：可能是另一个实例，也可能是刚释放互斥量正在退场的旧进程。
                if (Environment.TickCount64 >= listenerDeadline)
                {
                    return UnixBindOutcome.LiveListener;
                }

                Thread.Sleep(PollIntervalMilliseconds);
                continue;
            }

            // 文件背后没有活着的监听者：要么是上次进程留下的残留文件，要么是路径不可用。
            // 删除残留后重试；到达截止时间仍未成功则超时退出。
            try
            {
                File.Delete(socketPath);
            }
            catch (IOException)
            {
                // 文件不存在或暂不可删——交给下一次重试或超时退出。
            }

            if (Environment.TickCount64 >= retryDeadline)
            {
                return UnixBindOutcome.TimedOut;
            }

            Thread.Sleep(PollIntervalMilliseconds);
        }
    }

    /// <summary>
    /// 轮询一次信号：存在未消费的信号时返回 true 并复位（AutoReset 语义），
    /// 否则在时限内等待后返回 false。与 Windows 命名事件行为一致。
    /// </summary>
    /// <remarks>
    /// 端点可能已在退出清理中被释放（关闭请求阶段先停听，释放随后异步完成）：
    /// 此时按「没有更多信号」返回，而不是把释放竞态抛给轮询循环。
    /// </remarks>
    internal bool WaitOne(TimeSpan timeout)
    {
        try
        {
            if (windowsEvent is not null)
            {
                return windowsEvent.WaitOne(timeout);
            }

            return unixPending?.WaitOne(timeout) ?? false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    /// <summary>
    /// 由非首个实例调用：向首个实例发送指定的跨进程信号。尽力而为，绝不抛出异常。
    /// </summary>
    internal static void Raise(string signalName, LauncherDataRoot dataRoot)
    {
        ArgumentNullException.ThrowIfNull(dataRoot);

        if (OperatingSystem.IsWindows())
        {
            try
            {
                // create-or-open 与 Listen 相同：即使与第一个实例启动竞速，
                // 也会落在同一个内核事件对象上。
                using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, signalName);
                signal.Set();
            }
            catch
            {
                // 第一个实例可能尚未创建事件——忽略。
            }

            return;
        }

        RaiseAt(signalName, dataRoot.Root);
    }

    /// <summary>
    /// 测试缝：始终使用 Unix 域套接字发送信号，短重试以覆盖
    /// “第一个实例已抢到互斥量但尚未绑定套接字”的微小窗口。
    /// </summary>
    internal static void RaiseAt(string signalName, string socketDirectory)
    {
        var socketPath = GetSocketFilePath(socketDirectory, signalName);
        for (var attempt = 0; attempt < RaiseRetryAttempts; attempt++)
        {
            try
            {
                using var socket = Connect(socketPath);
                socket.Send([SignalByte]);
                return;
            }
            catch
            {
                // 监听端点尚未绑定（旧进程正在退出或新进程尚未启动）——短暂重试后放弃。
                Thread.Sleep(RaiseRetryIntervalMilliseconds);
            }
        }
    }

    /// <summary>
    /// 由信号名推导稳定的套接字文件路径。文件名保持短小：
    /// Unix 域套接字路径总长必须显著低于 108 字节，而用户名路径可能很长。
    /// </summary>
    internal static string GetSocketFilePath(string socketDirectory, string signalName)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(signalName));
        var suffix = Convert.ToHexString(hash.AsSpan(0, 6)).ToLowerInvariant();
        return Path.Combine(socketDirectory, $"cl-signal-{suffix}.sock");
    }

    private void AcceptLoop()
    {
        var listener = unixListener;
        var pending = unixPending;
        if (listener is null || pending is null)
        {
            return;
        }

        var buffer = new byte[16];
        while (!shutdownCts.IsCancellationRequested)
        {
            Socket client;
            try
            {
                client = listener.Accept();
            }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.OperationAborted
                or SocketError.Interrupted or SocketError.InvalidArgument)
            {
                break; // 监听套接字已被 Dispose 关闭。
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                Thread.Sleep(PollIntervalMilliseconds);
                continue;
            }

            using (client)
            {
                client.ReceiveTimeout = 2000;
                try
                {
                    if (client.Receive(buffer) > 0 && !shutdownCts.IsCancellationRequested)
                    {
                        // 与 Windows 命名 AutoReset 事件相同：短时间内多次 Raise 合并为一次唤醒。
                        pending.Set();
                    }
                }
                catch (SocketException)
                {
                    // 客户端在发送前就断开——忽略。
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
            }
        }
    }

    private Socket? TryBind(string socketPath)
    {
        var endpoint = new UnixDomainSocketEndPoint(socketPath);
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            socket.Bind(endpoint);
            socket.Listen(32);
            return socket;
        }
        catch (SocketException)
        {
            socket.Dispose();
            return null;
        }
        catch (IOException)
        {
            socket.Dispose();
            return null;
        }
    }

    /// <summary>
    /// 探测套接字文件背后是否有活着的监听者：能连上即有（连接会被接收循环读取并立即关闭，无副作用）。
    /// </summary>
    private static bool IsLiveListener(string socketPath)
    {
        try
        {
            using var probe = Connect(socketPath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static Socket Connect(string socketPath)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            socket.Connect(new UnixDomainSocketEndPoint(socketPath));
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 接收循环任务（绑定套接字后才有）；测试经它确认释放前循环确实结束。
    /// </summary>
    internal Task? AcceptLoopCompletion => acceptLoop;

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        shutdownCts.Cancel();
        // 先关闭监听套接字以中止阻塞的 Accept，并删除本实例绑定的 .sock 文件，再让接收循环自行退出。
        var socketPathToDelete = boundSocketPath;
        boundSocketPath = null;
        unixListener?.Dispose();
        if (socketPathToDelete is not null)
        {
            FileCleanup.TryDelete(socketPathToDelete);
        }

        var loop = acceptLoop;
        if (loop is null || loop.IsCompleted)
        {
            ReleaseEndpoints();
            return;
        }

        // 退出清理不阻塞调用线程：套接字已关闭，接收循环通常立刻返回；
        // 等待放到线程池并带明确上限，循环结束后才释放端点。
        _ = FinishThenReleaseEndpointsAsync(loop);
    }

    private async Task FinishThenReleaseEndpointsAsync(Task loop)
    {
        try
        {
            await loop.WaitAsync(TimeSpan.FromMilliseconds(AcceptLoopShutdownWaitMilliseconds)).ConfigureAwait(false);
        }
        catch
        {
            // 退出清理尽力而为：超时或循环异常都不再影响进程退出。
        }

        ReleaseEndpoints();
    }

    private void ReleaseEndpoints()
    {
        unixPending?.Dispose();
        windowsEvent?.Dispose();
        shutdownCts.Dispose();
    }
}
