using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// 通过执行运行时的版本命令（例如 <c>umu-run --version</c>）并捕获输出来验证可执行文件确实可用。
/// 仅检查磁盘上文件存在无法证明运行时能正常启动游戏；本探测返回包含解析版本或精确失败详情的结构化结果。
/// </summary>
internal static class RuntimeVersionProbe
{
    /// <summary>正常运行时执行版本命令的默认超时预算。</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan PostKillPipeDrainTimeout = TimeSpan.FromMilliseconds(500);

    private static readonly Regex VersionTokenPattern = new("""\d+(\.\d+)+""", RegexOptions.Compiled);

    public static async Task<RuntimeProbeResult> ProbeAsync(
        string executablePath,
        string versionArgument,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add(versionArgument);

        Process? process;
        try
        {
            process = Process.Start(startInfo);
        }
        catch (Exception exception)
            when (exception is InvalidOperationException or Win32Exception or PlatformNotSupportedException)
        {
            return new RuntimeProbeResult(
                RuntimeProbeFailureKind.ProcessStartFailed,
                ErrorMessage: exception.Message);
        }

        if (process is null)
        {
            return new RuntimeProbeResult(
                RuntimeProbeFailureKind.ProcessStartFailed,
                ErrorMessage: "Process.Start returned null.");
        }

        using (process)
        {
            try
            {
                // 在等待退出的同时并发排空两个输出管道，防止话多的运行时写满管道缓冲区导致探测死锁。
                var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
                var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
                var exitTask = process.WaitForExitAsync(cancellationToken);
                using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var completed = await Task
                    .WhenAny(exitTask, Task.Delay(timeout, delayCts.Token))
                    .ConfigureAwait(false);
                delayCts.Cancel();
                if (completed != exitTask)
                {
                    KillProcessTree(process);
                    cancellationToken.ThrowIfCancellationRequested();
                    var timedOutOutput = await ReadCapturedOutputAsync(outputTask, PostKillPipeDrainTimeout).ConfigureAwait(false);
                    var timedOutError = await ReadCapturedOutputAsync(errorTask, PostKillPipeDrainTimeout).ConfigureAwait(false);
                    return new RuntimeProbeResult(
                        RuntimeProbeFailureKind.TimedOut,
                        StandardOutput: timedOutOutput,
                        StandardError: timedOutError,
                        ErrorMessage: $"The version probe exceeded {timeout}.");
                }

                await exitTask.ConfigureAwait(false);
                var output = await ReadCapturedOutputAsync(outputTask).ConfigureAwait(false);
                var error = await ReadCapturedOutputAsync(errorTask).ConfigureAwait(false);
                var exitCode = TryReadExitCode(process);
                if (exitCode is not 0)
                {
                    return new RuntimeProbeResult(
                        RuntimeProbeFailureKind.NonZeroExit,
                        ExitCode: exitCode,
                        StandardOutput: output,
                        StandardError: error);
                }

                var version = ParseVersion(output, error);
                return version is null
                    ? new RuntimeProbeResult(
                        RuntimeProbeFailureKind.EmptyOutput,
                        ExitCode: exitCode,
                        StandardOutput: output,
                        StandardError: error)
                    : RuntimeProbeResult.Success(version, exitCode.Value, output, error);
            }
            catch (OperationCanceledException)
            {
                KillProcessTree(process);
                throw;
            }
        }
    }

    /// <summary>从版本命令的首行非空输出中提取纯版本号。</summary>
    internal static string? ParseVersion(string standardOutput, string standardError)
    {
        var firstLine = FirstNonEmptyLine(standardOutput) ?? FirstNonEmptyLine(standardError);
        if (firstLine is null)
        {
            return null;
        }

        // 如 "umu-launcher 1.4.4" → "1.4.4"、"wine-9.0" → "9.0"；若不含点分版本号，则保留整行作为版本文本。
        return VersionTokenPattern.Match(firstLine) is { Success: true } match
            ? match.Value
            : firstLine;
    }

    private static string? FirstNonEmptyLine(string text)
    {
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0)
            {
                return trimmed;
            }
        }

        return null;
    }

    private static int? TryReadExitCode(Process process)
    {
        try
        {
            return process.ExitCode;
        }
        catch (Exception exception)
            when (ProcessService.IsProcessUnavailable(exception))
        {
            // 例如在 Unix 上被信号终止时退出码不可读，按探测失败处理。
            return null;
        }
    }

    private static async Task<string> ReadCapturedOutputAsync(
        Task<string> outputTask,
        TimeSpan? boundedWait = null)
    {
        try
        {
            return boundedWait.HasValue
                ? await outputTask.WaitAsync(boundedWait.Value).ConfigureAwait(false)
                : await outputTask.ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return "<capture timed out>";
        }
        catch (Exception exception)
            when (exception is IOException or InvalidOperationException or ObjectDisposedException)
        {
            return $"<capture failed: {exception.Message}>";
        }
    }

    private static void KillProcessTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (AggregateException)
        {
            try
            {
                process.Kill();
            }
            catch (Exception fallbackException)
                when (ProcessService.IsProcessUnavailable(fallbackException))
            {
                // 进程已退出或不再可终止，无需继续清理。
            }
        }
        catch (Exception exception)
            when (ProcessService.IsProcessUnavailable(exception))
        {
            // 进程已退出或不再可终止，无需继续清理。
        }
    }
}
