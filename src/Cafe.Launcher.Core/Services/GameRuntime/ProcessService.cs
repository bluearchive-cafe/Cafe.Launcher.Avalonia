using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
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
                WindowsProcessImageProbe.CreateProber(),
                IsDeadSnapshotProcess,
                cancellationToken);
        return Task.FromResult(matches);
    }

    /// <summary>
    /// 终止属于 <paramref name="query"/> 的运行中游戏进程（Windows 走系统快照名字家族并排除可读路径位于
    /// 安装目录之外的同名进程与零线程僵尸进程，macOS 走系统快照名字家族，Linux 经 <c>/proc</c> 按启动器所有权标记、安装目录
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
                WindowsProcessImageProbe.CreateProber(),
                IsDeadSnapshotProcess,
                KillProcess,
                Environment.ProcessId,
                cancellationToken);
        return Task.FromResult(result);
    }

    /// <summary>系统快照扫描（区分路径命中、不可读与进程已退出）；枚举、路径探测与存活判定均可替换。</summary>
    internal static IReadOnlyList<string> FindRunningExeNamesBySnapshot(
        IReadOnlyList<string> knownNames,
        string? installDirectory,
        Func<Process[]> enumerateProcesses,
        Func<Process, ProcessImagePathProbe> probeImagePath,
        Func<Process, bool> isDeadProcess,
        CancellationToken cancellationToken)
    {
        var matches = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 一次快照走完；整体枚举失败必须与成功扫描但没有匹配区分。
        return ScanMatchingSnapshotProcesses(
            knownNames,
            installDirectory,
            enumerateProcesses,
            probeImagePath,
            isDeadProcess,
            excludedProcessId: null,
            (_, name) =>
            {
                if (seen.Add(name))
                {
                    matches.Add(name);
                }
            },
            () => (IReadOnlyList<string>)matches,
            cancellationToken);
    }

    /// <summary>
    /// 按与运行中门禁完全一致的家族规则（跳过僵尸/已退出进程、排除安装目录之外可读的同名进程、排除自身 PID）
    /// 返回命中进程的 PID 集合，供需要只操作本游戏进程窗口的调用方使用。整体枚举失败时抛给调用方决定回退策略。
    /// </summary>
    internal static HashSet<int> FindMatchingProcessIds(
        RunningGameQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!OperatingSystem.IsWindows() || query.KnownExeNames is null || query.KnownExeNames.Count == 0)
        {
            return [];
        }

        return FindMatchingProcessIdsBySnapshot(
            query.KnownExeNames,
            query.InstallDirectory,
            Process.GetProcesses,
            WindowsProcessImageProbe.CreateProber(),
            IsDeadSnapshotProcess,
            Environment.ProcessId,
            cancellationToken);
    }

    internal static HashSet<int> FindMatchingProcessIdsBySnapshot(
        IReadOnlyList<string> knownNames,
        string? installDirectory,
        Func<Process[]> enumerateProcesses,
        Func<Process, ProcessImagePathProbe> probeImagePath,
        Func<Process, bool> isDeadProcess,
        int excludedProcessId,
        CancellationToken cancellationToken)
    {
        var ids = new HashSet<int>();
        return ScanMatchingSnapshotProcesses(
            knownNames,
            installDirectory,
            enumerateProcesses,
            probeImagePath,
            isDeadProcess,
            excludedProcessId,
            (process, _) => ids.Add(process.Id),
            () => ids,
            cancellationToken);
    }

    /// <summary>按系统快照终止属于安装目录的存活名字家族进程（区分路径命中、不可读与进程已退出）。</summary>
    internal static GameProcessTerminationResult TerminateBySnapshot(
        IReadOnlyList<string> knownNames,
        string? installDirectory,
        Func<Process[]> enumerateProcesses,
        Func<Process, ProcessImagePathProbe> probeImagePath,
        Func<Process, bool> isDeadProcess,
        Func<Process, ProcessKillOutcome> killProcess,
        int currentProcessId,
        CancellationToken cancellationToken)
    {
        if (knownNames.Count == 0)
        {
            return new GameProcessTerminationResult(GameProcessTerminationStatus.NotRunning, [], []);
        }

        var accumulator = new TerminationAccumulator();
        return ScanMatchingSnapshotProcesses(
            knownNames,
            installDirectory,
            enumerateProcesses,
            probeImagePath,
            isDeadProcess,
            currentProcessId,
            (process, name) => accumulator.Record(killProcess(process), name, isFamilyName: true, name),
            accumulator.Build,
            cancellationToken);
    }

    private static TResult ScanMatchingSnapshotProcesses<TResult>(
        IReadOnlyList<string> knownNames,
        string? installDirectory,
        Func<Process[]> enumerateProcesses,
        Func<Process, ProcessImagePathProbe> probeImagePath,
        Func<Process, bool> isDeadProcess,
        int? excludedProcessId,
        Action<Process, string> onMatch,
        Func<TResult> buildResult,
        CancellationToken cancellationToken)
    {
        // 单次快照扫描入口预解析安装目录真实路径，避免逐进程重复解析 symlink/junction/subst。
        var resolvedInstallDirectory = ResolvedInstallDirectory.Create(installDirectory);
        return ScanSnapshot(enumerateProcesses, processes =>
        {
            for (var index = 0; index < processes.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var process = processes[index];
                if (excludedProcessId.HasValue && ProcessMetadata.TryReadId(process) == excludedProcessId.Value)
                {
                    continue;
                }

                var name = TryReadProcessName(process);
                if (name.Length == 0 || !GameProcessNames.BelongsToFamily(name, knownNames))
                {
                    continue;
                }

                if (isDeadProcess(process))
                {
                    continue;
                }

                var imageProbe = probeImagePath(process);
                if (imageProbe.Status == ProcessImagePathProbeStatus.ProcessExited)
                {
                    continue;
                }

                if (resolvedInstallDirectory.HasRoot
                    && imageProbe.Status == ProcessImagePathProbeStatus.Found
                    && !resolvedInstallDirectory.Matches(imageProbe.ImagePath))
                {
                    continue;
                }

                onMatch(process, name);
            }

            return buildResult();
        });
    }

    /// <summary>枚举一次进程快照并交给 <paramref name="scan"/>，无论成功、取消或异常都释放快照里的全部 <see cref="Process"/>。</summary>
    private static TResult ScanSnapshot<TResult>(Func<Process[]> enumerateProcesses, Func<Process[], TResult> scan)
    {
        var processes = enumerateProcesses();
        try
        {
            return scan(processes);
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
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

        var accumulator = new TerminationAccumulator();
        foreach (var match in matches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            accumulator.Record(
                killProcessById(match.ProcessId),
                match.DisplayName,
                match.IsFamilyName,
                $"{match.DisplayName} (PID {match.ProcessId})");
        }

        return accumulator.Build();
    }

    internal sealed class TerminationAccumulator
    {
        private readonly List<string> terminatedFamilyNames = [];
        private readonly List<string> terminatedStrongNames = [];
        private readonly List<string> failedNames = [];
        private readonly HashSet<string> seenTerminatedFamily = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> seenTerminatedStrong = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> seenFailed = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> diagnostics = [];
        private int terminatedCount;
        private int failedCount;

        public void Record(ProcessKillOutcome outcome, string displayName, bool isFamilyName, string diagnosticLabel)
        {
            if (outcome.Succeeded)
            {
                terminatedCount++;
                var (seen, target) = isFamilyName
                    ? (seenTerminatedFamily, terminatedFamilyNames)
                    : (seenTerminatedStrong, terminatedStrongNames);
                if (seen.Add(displayName))
                {
                    target.Add(displayName);
                }

                return;
            }

            failedCount++;
            if (seenFailed.Add(displayName))
            {
                failedNames.Add(displayName);
            }

            if (!string.IsNullOrWhiteSpace(outcome.FailureReason))
            {
                diagnostics.Add($"{diagnosticLabel}: {outcome.FailureReason}");
            }
        }

        public void AddDiagnostic(string? diagnostic)
        {
            if (!string.IsNullOrWhiteSpace(diagnostic))
            {
                diagnostics.Add(diagnostic);
            }
        }

        public void Merge(GameProcessTerminationResult result, RunningGameQuery query)
        {
            foreach (var name in result.TerminatedProcessNames)
            {
                var isFamilyName = query.KnownExeNames.Count > 0
                    && GameProcessNames.BelongsToFamily(name, query.KnownExeNames);
                Record(ProcessKillOutcome.Terminated(), name, isFamilyName, name);
            }

            foreach (var name in result.FailedProcessNames)
            {
                Record(ProcessKillOutcome.Failed(null), name, isFamilyName: false, name);
            }

            AddDiagnostic(result.DiagnosticDetail);
        }

        // 有可读的家族名时优先展示家族名，与 LinuxProcessScanner.SelectRunning 口径一致；
        // 失败进程名始终完整保留，不隐瞒任何未能终止的辅助进程。
        public GameProcessTerminationResult Build() =>
            BuildTerminationResult(
                terminatedCount,
                failedCount,
                terminatedFamilyNames.Count > 0 ? terminatedFamilyNames : terminatedStrongNames,
                failedNames,
                diagnostics);
    }

    internal static ProcessKillOutcome KillProcess(Process process)
    {
        try
        {
            if (ProcessMetadata.TryHasExited(process))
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
                if (ProcessMetadata.TryHasExited(process))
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
        || (exception is Win32Exception && ProcessMetadata.TryHasExited(process));

    private static bool IsTerminationFailure(Exception exception) =>
        exception is Win32Exception or NotSupportedException or UnauthorizedAccessException;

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

        return ResolvedInstallDirectory.Create(installDirectory).Matches(processImagePath);
    }

    private readonly record struct ResolvedInstallDirectory(string NormalizedRoot, string? RealRoot)
    {
        public bool HasRoot => !string.IsNullOrEmpty(NormalizedRoot);

        public static ResolvedInstallDirectory Create(string? installDirectory)
        {
            if (string.IsNullOrWhiteSpace(installDirectory))
            {
                return default;
            }

            try
            {
                var root = NormalizeComparablePath(installDirectory)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (root.Length == 0)
                {
                    return default;
                }

                // 安装目录可能是符号链接、NTFS Junction 或 subst 虚拟盘，而内核返回的是解析后的真实路径。
                return new ResolvedInstallDirectory(root, TryResolveRealDirectoryPath(root));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return default;
            }
        }

        public bool Matches(string? processImagePath)
        {
            if (!HasRoot || string.IsNullOrWhiteSpace(processImagePath))
            {
                return true;
            }

            try
            {
                var image = NormalizeComparablePath(processImagePath);
                if (IsPathUnderRoot(image, NormalizedRoot))
                {
                    return true;
                }

                return RealRoot is not null && IsPathUnderRoot(image, RealRoot);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return true;
            }
        }
    }

    private static bool IsPathUnderRoot(string image, string root)
    {
        if (image.Length <= root.Length
            || !image.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var boundary = image[root.Length];
        return boundary == Path.DirectorySeparatorChar || boundary == Path.AltDirectorySeparatorChar;
    }

    private static string? TryResolveRealDirectoryPath(string normalizedRoot)
    {
        try
        {
            var candidate = normalizedRoot;
            if (OperatingSystem.IsWindows())
            {
                var expandedSubst = WindowsProcessImageProbe.TryExpandSubstPath(candidate);
                if (!string.IsNullOrWhiteSpace(expandedSubst))
                {
                    candidate = NormalizeComparablePath(expandedSubst)
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                }
            }

            if (Directory.Exists(candidate))
            {
                var resolved = new DirectoryInfo(candidate).ResolveLinkTarget(returnFinalTarget: true);
                if (resolved is not null)
                {
                    candidate = NormalizeComparablePath(resolved.FullName)
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                }
            }

            return !string.Equals(candidate, normalizedRoot, StringComparison.OrdinalIgnoreCase) && candidate.Length > 0
                ? candidate
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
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
    /// Windows 进程快照里的已退出或僵尸进程（例如反作弊/驱动持有句柄导致进程对象滞留，实测
    /// <c>Threads.Count == 0</c> 且 <c>QueryFullProcessImageNameW</c> 返回 <c>ERROR_GEN_FAILURE</c>）
    /// 不再拥有任何存活线程，不能继续视作运行中游戏。<see cref="ProcessMetadata.TryHasExited"/> 在访问被拒时返回 false，
    /// 不影响受反作弊保护的存活进程。
    /// </summary>
    private static bool IsDeadSnapshotProcess(Process process)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        if (ProcessMetadata.TryHasExited(process))
        {
            return true;
        }

        try
        {
            return process.Threads.Count == 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return false;
        }
    }
}

internal enum ProcessImagePathProbeStatus
{
    Found,
    Unreadable,
    ProcessExited
}

internal readonly record struct ProcessImagePathProbe(ProcessImagePathProbeStatus Status, string? ImagePath)
{
    public static ProcessImagePathProbe Found(string path) => new(ProcessImagePathProbeStatus.Found, path);

    public static ProcessImagePathProbe Unreadable() => new(ProcessImagePathProbeStatus.Unreadable, null);

    public static ProcessImagePathProbe ProcessExited() => new(ProcessImagePathProbeStatus.ProcessExited, null);
}

internal readonly record struct ProcessKillOutcome(bool Succeeded, string? FailureReason)
{
    public static ProcessKillOutcome Terminated() => new(true, null);

    public static ProcessKillOutcome Failed(string? reason) => new(false, reason);
}
