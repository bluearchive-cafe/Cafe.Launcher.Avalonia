using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services.GameRuntime;

public static class ProcessService
{
    /// <summary>
    /// 当前正在运行、且名字属于 <paramref name="knownNames"/> 这一族的进程名（不含扩展名，去重）。
    /// 成功扫描的空结果表示没有；整体枚举失败向调用方传播，由调用方决定是否放行或重试。
    /// 名字取自系统快照，因此反作弊保护不了它——被保护的是镜像路径，不是名字。
    /// </summary>
    public static Task<IReadOnlyList<string>> FindRunningExeNamesAsync(
        IReadOnlyList<string> knownNames,
        CancellationToken cancellationToken = default) =>
        FindRunningGameProcessesAsync(new RunningGameQuery(knownNames), cancellationToken);

    /// <summary>
    /// 同 <see cref="FindRunningExeNamesAsync"/>，但额外接收安装目录：Linux 上用它经 <c>/proc</c>
    /// 的 <c>maps</c> 认出映射着安装目录的进程（覆盖运行时标记不在场的外部启动）。
    /// </summary>
    public static Task<IReadOnlyList<string>> FindRunningGameProcessesAsync(
        RunningGameQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.KnownExeNames is null || query.KnownExeNames.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<string>>([]);
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Linux 走 /proc：comm 被内核截断，改以启动器所有权标记为主、安装目录 maps 与家族名为辅
        // （ADR-036）。Windows 走系统快照名字家族，并在可读出镜像路径时排除安装目录之外的同名进程
        // （如 Steam 国际服 BlueArchive.exe），反作弊保护导致路径不可读时回退名字家族。
        var matches = OperatingSystem.IsLinux()
            ? LinuxProcessScanner.Scan(query, cancellationToken)
            : FindRunningExeNamesBySnapshot(
                query.KnownExeNames,
                query.InstallDirectory,
                Process.GetProcesses,
                TryReadProcessImagePath,
                cancellationToken);
        return Task.FromResult(matches);
    }

    /// <summary>
    /// 终止属于 <paramref name="query"/> 的运行中游戏进程（Windows 走系统快照名字家族并排除可读路径位于
    /// 安装目录之外的同名进程，macOS 走系统快照名字家族，Linux 经 <c>/proc</c> 按启动器所有权标记、安装目录
    /// 映射与名字家族），绝不终止当前启动器进程。
    /// 整体枚举失败向上传播；逐进程访问被拒写入 <see cref="GameProcessTerminationResult.FailedProcessNames"/>，
    /// 在扫描与终止之间已退出的进程按已终止处理。
    /// </summary>
    public static Task<GameProcessTerminationResult> TerminateGameProcessesAsync(
        RunningGameQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var result = OperatingSystem.IsLinux()
            ? TerminateByLinuxScan(query, "/proc", KillProcessById, Environment.ProcessId, cancellationToken)
            : TerminateBySnapshot(
                query.KnownExeNames ?? [],
                query.InstallDirectory,
                Process.GetProcesses,
                TryReadProcessImagePath,
                KillProcess,
                Environment.ProcessId,
                cancellationToken);
        return Task.FromResult(result);
    }

    /// <summary>系统快照扫描；枚举入口可替换，以覆盖 OS 枚举失败而无需影响真实进程。</summary>
    internal static IReadOnlyList<string> FindRunningExeNamesBySnapshot(
        IReadOnlyList<string> knownNames,
        Func<Process[]> enumerateProcesses,
        CancellationToken cancellationToken) =>
        FindRunningExeNamesBySnapshot(
            knownNames,
            installDirectory: null,
            enumerateProcesses,
            static _ => null,
            cancellationToken);

    /// <summary>系统快照扫描（含安装目录归属过滤）；枚举与镜像路径读取入口均可替换。</summary>
    internal static IReadOnlyList<string> FindRunningExeNamesBySnapshot(
        IReadOnlyList<string> knownNames,
        string? installDirectory,
        Func<Process[]> enumerateProcesses,
        Func<Process, string?> tryReadImagePath,
        CancellationToken cancellationToken)
    {
        var matches = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasInstallDirectory = !string.IsNullOrWhiteSpace(installDirectory);
        // 一次快照走完；整体枚举失败必须与成功扫描但没有匹配区分。
        foreach (var process in enumerateProcesses())
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (process)
            {
                var name = TryReadProcessName(process);
                if (name.Length == 0 || !GameProcessNames.BelongsToFamily(name, knownNames))
                {
                    continue;
                }

                if (hasInstallDirectory && !MatchesInstallDirectory(tryReadImagePath(process), installDirectory))
                {
                    continue;
                }

                if (seen.Add(name))
                {
                    matches.Add(name);
                }
            }
        }

        return matches;
    }

    /// <summary>按系统快照终止名字家族匹配的进程；枚举与终止入口均可替换，便于单元测试。</summary>
    internal static GameProcessTerminationResult TerminateBySnapshot(
        IReadOnlyList<string> knownNames,
        Func<Process[]> enumerateProcesses,
        Func<Process, ProcessKillOutcome> killProcess,
        int currentProcessId,
        CancellationToken cancellationToken) =>
        TerminateBySnapshot(
            knownNames,
            installDirectory: null,
            enumerateProcesses,
            static _ => null,
            killProcess,
            currentProcessId,
            cancellationToken);

    /// <summary>按系统快照终止属于安装目录的名字家族进程；枚举、镜像路径读取与终止入口均可替换。</summary>
    internal static GameProcessTerminationResult TerminateBySnapshot(
        IReadOnlyList<string> knownNames,
        string? installDirectory,
        Func<Process[]> enumerateProcesses,
        Func<Process, string?> tryReadImagePath,
        Func<Process, ProcessKillOutcome> killProcess,
        int currentProcessId,
        CancellationToken cancellationToken)
    {
        if (knownNames.Count == 0)
        {
            return new GameProcessTerminationResult(GameProcessTerminationStatus.NotRunning, [], []);
        }

        var processes = enumerateProcesses();
        var terminatedNames = new List<string>();
        var failedNames = new List<string>();
        var seenTerminated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenFailed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var diagnostics = new List<string>();
        var terminatedCount = 0;
        var failedCount = 0;
        var hasInstallDirectory = !string.IsNullOrWhiteSpace(installDirectory);

        try
        {
            for (var index = 0; index < processes.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var process = processes[index];
                if (TryReadProcessId(process) == currentProcessId)
                {
                    continue;
                }

                var name = TryReadProcessName(process);
                if (name.Length == 0 || !GameProcessNames.BelongsToFamily(name, knownNames))
                {
                    continue;
                }

                if (hasInstallDirectory && !MatchesInstallDirectory(tryReadImagePath(process), installDirectory))
                {
                    continue;
                }

                var outcome = killProcess(process);
                if (outcome.Succeeded)
                {
                    terminatedCount++;
                    if (seenTerminated.Add(name))
                    {
                        terminatedNames.Add(name);
                    }
                }
                else
                {
                    failedCount++;
                    if (seenFailed.Add(name))
                    {
                        failedNames.Add(name);
                    }

                    if (!string.IsNullOrWhiteSpace(outcome.FailureReason))
                    {
                        diagnostics.Add($"{name}: {outcome.FailureReason}");
                    }
                }
            }
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        return BuildTerminationResult(terminatedCount, failedCount, terminatedNames, failedNames, diagnostics);
    }

    /// <summary>Linux 经 <c>/proc</c> 终止所有命中游戏进程；proc 根与按 PID 终止均可替换。</summary>
    internal static GameProcessTerminationResult TerminateByLinuxScan(
        RunningGameQuery query,
        string procRoot,
        Func<int, ProcessKillOutcome> killProcessById,
        int currentProcessId,
        CancellationToken cancellationToken)
    {
        var matches = LinuxProcessScanner.FindMatchingProcesses(query, procRoot, currentProcessId, cancellationToken);
        if (matches.Count == 0)
        {
            return new GameProcessTerminationResult(GameProcessTerminationStatus.NotRunning, [], []);
        }

        var terminatedFamilyNames = new List<string>();
        var terminatedStrongNames = new List<string>();
        var failedNames = new List<string>();
        var seenTerminatedFamily = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenTerminatedStrong = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenFailed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var diagnostics = new List<string>();
        var terminatedCount = 0;
        var failedCount = 0;

        foreach (var match in matches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var outcome = killProcessById(match.ProcessId);
            if (outcome.Succeeded)
            {
                terminatedCount++;
                if (match.IsFamilyName)
                {
                    if (seenTerminatedFamily.Add(match.DisplayName))
                    {
                        terminatedFamilyNames.Add(match.DisplayName);
                    }
                }
                else if (seenTerminatedStrong.Add(match.DisplayName))
                {
                    terminatedStrongNames.Add(match.DisplayName);
                }
            }
            else
            {
                failedCount++;
                if (seenFailed.Add(match.DisplayName))
                {
                    failedNames.Add(match.DisplayName);
                }

                if (!string.IsNullOrWhiteSpace(outcome.FailureReason))
                {
                    diagnostics.Add($"{match.DisplayName} (PID {match.ProcessId}): {outcome.FailureReason}");
                }
            }
        }

        // 有可读的家族名时优先展示家族名，与 LinuxProcessScanner.SelectRunning 口径一致；
        // 失败进程名始终完整保留，不隐瞒任何未能终止的辅助进程。
        var displayTerminated = terminatedFamilyNames.Count > 0 ? terminatedFamilyNames : terminatedStrongNames;
        return BuildTerminationResult(terminatedCount, failedCount, displayTerminated, failedNames, diagnostics);
    }

    internal static ProcessKillOutcome KillProcess(Process process)
    {
        try
        {
            if (TryHasExited(process))
            {
                return ProcessKillOutcome.Terminated();
            }

            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (AggregateException)
            {
                // 子进程可能已退出或受保护；若目标本身仍存活，退回直接终止目标进程。
                if (TryHasExited(process))
                {
                    return ProcessKillOutcome.Terminated();
                }

                try
                {
                    process.Kill();
                }
                catch (Exception fallbackEx) when (IsAlreadyExited(fallbackEx, process))
                {
                    return ProcessKillOutcome.Terminated();
                }
                catch (Exception fallbackEx) when (IsTerminationFailure(fallbackEx))
                {
                    return ProcessKillOutcome.Failed(fallbackEx.Message);
                }
            }

            return ProcessKillOutcome.Terminated();
        }
        catch (Exception ex) when (IsAlreadyExited(ex, process))
        {
            return ProcessKillOutcome.Terminated();
        }
        catch (Exception ex) when (IsTerminationFailure(ex))
        {
            return ProcessKillOutcome.Failed(ex.Message);
        }
    }

    internal static ProcessKillOutcome KillProcessById(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return KillProcess(process);
        }
        catch (ArgumentException)
        {
            // 进程在扫描与终止之间已经退出。
            return ProcessKillOutcome.Terminated();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            return ProcessKillOutcome.Terminated();
        }
        catch (Exception ex) when (IsTerminationFailure(ex))
        {
            return ProcessKillOutcome.Failed(ex.Message);
        }
    }

    internal static GameProcessTerminationResult BuildTerminationResult(
        int terminatedCount,
        int failedCount,
        IReadOnlyList<string> terminatedNames,
        IReadOnlyList<string> failedNames,
        IReadOnlyList<string> diagnostics)
    {
        var status = (terminatedCount, failedCount) switch
        {
            (0, 0) => GameProcessTerminationStatus.NotRunning,
            (_, 0) => GameProcessTerminationStatus.Terminated,
            (0, _) => GameProcessTerminationStatus.Failed,
            _ => GameProcessTerminationStatus.PartiallyTerminated
        };
        var detail = diagnostics.Count == 0 ? null : string.Join("; ", diagnostics);
        return new GameProcessTerminationResult(status, terminatedNames, failedNames, detail);
    }

    private static bool IsAlreadyExited(Exception exception, Process process) =>
        exception is InvalidOperationException or ObjectDisposedException
        || (exception is Win32Exception && TryHasExited(process));

    private static bool IsTerminationFailure(Exception exception) =>
        exception is Win32Exception or NotSupportedException or UnauthorizedAccessException;

    private static bool TryHasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    private static int? TryReadProcessId(Process process)
    {
        try
        {
            return process.Id;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            return null;
        }
    }

    /// <summary>
    /// 进程句柄已不可用：进程已退出、句柄已释放，或无权访问它。
    /// </summary>
    /// <remarks>
    /// <para>调用方的回退值各不相同（读不到「是否退出」就当作已退出、读不到退出码就报 -1、
    /// 观察与释放失败即忽略），但「哪些异常属于这一类」是同一个判据，不该逐处重写——重写
    /// 会让一次遗漏看起来像一次刻意的收窄。</para>
    /// <para>逐进程读名字还容忍 <see cref="NotSupportedException"/>；整体枚举失败另由
    /// <see cref="IsEnumerationFailure"/> 分类，不能等同于某个进程句柄失效。</para>
    /// </remarks>
    internal static bool IsProcessUnavailable(Exception exception) =>
        exception is InvalidOperationException or Win32Exception or ObjectDisposedException;

    /// <summary>系统进程快照或 proc 根整体不可读；取消与程序错误不属于可放行的扫描失败。</summary>
    internal static bool IsEnumerationFailure(Exception exception) =>
        exception is InvalidOperationException or Win32Exception or System.IO.IOException or UnauthorizedAccessException;

    /// <summary>
    /// 从系统快照读进程名，读不到（枚举与读取之间已退出、或访问被拒）返回空串。反作弊保护的
    /// 是镜像路径而不是名字，所以「游戏运行中」闸门靠的正是这次读取；进程名提取的唯一定义，
    /// <see cref="GameProcessTracker"/> 注册时记名也走这里。
    /// </summary>
    internal static string TryReadProcessName(Process process)
    {
        try
        {
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return "";
        }
    }

    /// <summary>
    /// 判断候选进程的可执行文件路径是否归属于 <paramref name="installDirectory"/>。
    /// 未提供安装目录、或路径因反作弊保护无法读取时返回 true（回退名字家族判据，ADR-032）；
    /// 仅当明确读出进程镜像路径且其位于安装目录之外时返回 false，以排除 Steam 国际服等同可执行文件名的进程。
    /// </summary>
    internal static bool MatchesInstallDirectory(string? processImagePath, string? installDirectory)
    {
        if (string.IsNullOrWhiteSpace(installDirectory) || string.IsNullOrWhiteSpace(processImagePath))
        {
            return true;
        }

        try
        {
            var root = NormalizeComparablePath(installDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (root.Length == 0)
            {
                return true;
            }

            var image = NormalizeComparablePath(processImagePath);
            if (image.Length <= root.Length
                || !image.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var boundary = image[root.Length];
            return boundary == Path.DirectorySeparatorChar || boundary == Path.AltDirectorySeparatorChar;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return true;
        }
    }

    private static string NormalizeComparablePath(string path)
    {
        var trimmed = path.Trim();
        if (trimmed.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = @"\\" + trimmed[8..];
        }
        else if (trimmed.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            trimmed = trimmed[4..];
        }

        return Path.GetFullPath(trimmed);
    }

    /// <summary>
    /// 仅在 Windows 上以最小查询权限读取进程完整镜像路径；反作弊保护拒绝访问或进程已退出时返回 null，
    /// 由调用方回退到名字家族判据。非 Windows 平台返回 null（macOS 游戏运行于兼容层，镜像路径不在游戏目录内）。
    /// </summary>
    private static string? TryReadProcessImagePath(Process process)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var processId = TryReadProcessId(process);
        if (!processId.HasValue)
        {
            return null;
        }

        var handle = OpenProcess(ProcessQueryLimitedInformation, bInheritHandle: false, processId.Value);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var capacity = 512;
            while (capacity <= MaxWindowsImagePathCapacity)
            {
                var buffer = new char[capacity];
                var size = (uint)buffer.Length;
                if (QueryFullProcessImageNameW(handle, 0, buffer, ref size))
                {
                    return size > 0 ? new string(buffer, 0, (int)size) : null;
                }

                if (Marshal.GetLastWin32Error() != ErrorInsufficientBuffer)
                {
                    return null;
                }

                capacity *= 2;
            }

            return null;
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ErrorInsufficientBuffer = 122;
    private const int MaxWindowsImagePathCapacity = 32768;

    // 经典 DllImport：不使用指针封送，允许项目保持 AllowUnsafeBlocks=false。
    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr OpenProcess(
        uint dwDesiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle,
        int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(
        IntPtr hProcess,
        uint dwFlags,
        [Out] char[] lpExeName,
        ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}

internal readonly record struct ProcessKillOutcome(bool Succeeded, string? FailureReason)
{
    public static ProcessKillOutcome Terminated() => new(true, null);

    public static ProcessKillOutcome Failed(string? reason) => new(false, reason);
}
