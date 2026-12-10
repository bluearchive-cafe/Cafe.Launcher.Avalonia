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
                CreateProcessImagePathProber(),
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
                CreateProcessImagePathProber(),
                IsDeadSnapshotProcess,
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
            static _ => false,
            cancellationToken);

    /// <summary>系统快照扫描（含安装目录归属过滤）；枚举与镜像路径读取入口均可替换。</summary>
    internal static IReadOnlyList<string> FindRunningExeNamesBySnapshot(
        IReadOnlyList<string> knownNames,
        string? installDirectory,
        Func<Process[]> enumerateProcesses,
        Func<Process, string?> tryReadImagePath,
        CancellationToken cancellationToken) =>
        FindRunningExeNamesBySnapshot(
            knownNames,
            installDirectory,
            enumerateProcesses,
            tryReadImagePath,
            static _ => false,
            cancellationToken);

    /// <summary>系统快照扫描（含安装目录归属与僵尸进程过滤）；枚举、镜像路径读取与存活判定均可替换。</summary>
    internal static IReadOnlyList<string> FindRunningExeNamesBySnapshot(
        IReadOnlyList<string> knownNames,
        string? installDirectory,
        Func<Process[]> enumerateProcesses,
        Func<Process, string?> tryReadImagePath,
        Func<Process, bool> isDeadProcess,
        CancellationToken cancellationToken) =>
        FindRunningExeNamesBySnapshot(
            knownNames,
            installDirectory,
            enumerateProcesses,
            process => ProcessImagePathProbe.FromNullablePath(tryReadImagePath(process)),
            isDeadProcess,
            cancellationToken);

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
        // 单次快照扫描入口预解析安装目录真实路径，避免逐进程重复解析 symlink/junction/subst。
        var resolvedInstallDirectory = ResolvedInstallDirectory.Create(installDirectory);
        // 一次快照走完；整体枚举失败必须与成功扫描但没有匹配区分。
        var processes = enumerateProcesses();
        try
        {
            for (var index = 0; index < processes.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var process = processes[index];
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

                if (seen.Add(name))
                {
                    matches.Add(name);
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
            static _ => false,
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
        CancellationToken cancellationToken) =>
        TerminateBySnapshot(
            knownNames,
            installDirectory,
            enumerateProcesses,
            tryReadImagePath,
            static _ => false,
            killProcess,
            currentProcessId,
            cancellationToken);

    /// <summary>按系统快照终止属于安装目录的存活名字家族进程；枚举、镜像路径读取、存活判定与终止入口均可替换。</summary>
    internal static GameProcessTerminationResult TerminateBySnapshot(
        IReadOnlyList<string> knownNames,
        string? installDirectory,
        Func<Process[]> enumerateProcesses,
        Func<Process, string?> tryReadImagePath,
        Func<Process, bool> isDeadProcess,
        Func<Process, ProcessKillOutcome> killProcess,
        int currentProcessId,
        CancellationToken cancellationToken) =>
        TerminateBySnapshot(
            knownNames,
            installDirectory,
            enumerateProcesses,
            process => ProcessImagePathProbe.FromNullablePath(tryReadImagePath(process)),
            isDeadProcess,
            killProcess,
            currentProcessId,
            cancellationToken);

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

        var processes = enumerateProcesses();
        var terminatedNames = new List<string>();
        var failedNames = new List<string>();
        var seenTerminated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenFailed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var diagnostics = new List<string>();
        var terminatedCount = 0;
        var failedCount = 0;
        var resolvedInstallDirectory = ResolvedInstallDirectory.Create(installDirectory);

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
                var expandedSubst = TryExpandWindowsSubstPath(candidate);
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
    /// 不再拥有任何存活线程，不能继续视作运行中游戏。<c>TryHasExited</c> 在访问被拒时返回 false，
    /// 不影响受反作弊保护的存活进程。
    /// </summary>
    private static bool IsDeadSnapshotProcess(Process process)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        if (TryHasExited(process))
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

    /// <summary>
    /// 为单次快照扫描构造镜像路径探测器，按单次扫描惰性缓存 Windows 盘符设备映射表，
    /// 避免多个受保护进程进入内核回退路径时重复枚举逻辑盘符与调用 <c>QueryDosDeviceW</c>。
    /// </summary>
    private static Func<Process, ProcessImagePathProbe> CreateProcessImagePathProber()
    {
        IReadOnlyList<(string Drive, string DevicePrefix)>? cachedDriveMappings = null;
        IReadOnlyList<(string Drive, string DevicePrefix)> GetDriveMappings() =>
            cachedDriveMappings ??= GetWindowsDriveDeviceMappings();
        return process => ProbeProcessImagePath(process, GetDriveMappings);
    }

    /// <summary>
    /// 仅在 Windows 上探测进程完整镜像路径：优先以最小查询权限调用 <c>QueryFullProcessImageNameW</c>；
    /// 句柄被拒绝时尝试通过 <c>NtQuerySystemInformation(SystemProcessIdInformation)</c> 从内核直接读取
    /// 镜像路径（不依赖 <c>OpenProcess</c>，可穿透句柄降权）；明确检测到进程已不存在或正在终止时返回
    /// <see cref="ProcessImagePathProbeStatus.ProcessExited"/>，其余不可读场景回退名字家族判据。
    /// 非 Windows 平台返回不可读（macOS 游戏运行于兼容层，镜像路径不在游戏目录内）。
    /// </summary>
    private static ProcessImagePathProbe ProbeProcessImagePath(
        Process process,
        Func<IReadOnlyList<(string Drive, string DevicePrefix)>> getDriveMappings)
    {
        if (!OperatingSystem.IsWindows())
        {
            return ProcessImagePathProbe.Unreadable();
        }

        var processId = TryReadProcessId(process);
        if (!processId.HasValue)
        {
            return ProcessImagePathProbe.ProcessExited();
        }

        var handle = OpenProcess(ProcessQueryLimitedInformation, bInheritHandle: false, processId.Value);
        if (handle == IntPtr.Zero)
        {
            var openError = Marshal.GetLastWin32Error();
            if (openError == ErrorInvalidParameter)
            {
                return ProcessImagePathProbe.ProcessExited();
            }

            if (openError == ErrorAccessDenied)
            {
                return ProbeProcessImagePathFromKernel(processId.Value, getDriveMappings);
            }

            return ProcessImagePathProbe.Unreadable();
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
                    return size > 0
                        ? ProcessImagePathProbe.Found(new string(buffer, 0, (int)size))
                        : ProcessImagePathProbe.Unreadable();
                }

                var queryError = Marshal.GetLastWin32Error();
                if (queryError == ErrorInsufficientBuffer)
                {
                    capacity *= 2;
                    continue;
                }

                if (queryError is ErrorGenFailure or ErrorPartialCopy && TryHasExited(process))
                {
                    return ProcessImagePathProbe.ProcessExited();
                }

                return ProbeProcessImagePathFromKernel(processId.Value, getDriveMappings);
            }

            return ProcessImagePathProbe.Unreadable();
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    private static ProcessImagePathProbe ProbeProcessImagePathFromKernel(
        int processId,
        Func<IReadOnlyList<(string Drive, string DevicePrefix)>> getDriveMappings)
    {
        var capacityBytes = 1024;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var buffer = Marshal.AllocHGlobal(capacityBytes);
            try
            {
                var info = new SystemProcessIdInformation
                {
                    ProcessId = new IntPtr(processId),
                    ImageName = new UnicodeString
                    {
                        Length = 0,
                        MaximumLength = (ushort)Math.Min(capacityBytes, ushort.MaxValue),
                        Buffer = buffer
                    }
                };

                var status = NtQuerySystemInformation(
                    SystemProcessIdInformationClass,
                    ref info,
                    Marshal.SizeOf<SystemProcessIdInformation>(),
                    out _);

                if (status == StatusInfoLengthMismatch && info.ImageName.MaximumLength > capacityBytes)
                {
                    capacityBytes = info.ImageName.MaximumLength;
                    continue;
                }

                if (status is StatusInvalidCid or StatusProcessIsTerminating)
                {
                    return ProcessImagePathProbe.ProcessExited();
                }

                if (status < 0 || info.ImageName.Length == 0)
                {
                    return ProcessImagePathProbe.Unreadable();
                }

                var ntPath = Marshal.PtrToStringUni(info.ImageName.Buffer, info.ImageName.Length / 2);
                if (string.IsNullOrWhiteSpace(ntPath))
                {
                    return ProcessImagePathProbe.Unreadable();
                }

                var dosPath = TryMapNtDevicePath(ntPath, getDriveMappings());
                return string.IsNullOrWhiteSpace(dosPath)
                    ? ProcessImagePathProbe.Unreadable()
                    : ProcessImagePathProbe.Found(dosPath);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return ProcessImagePathProbe.Unreadable();
    }

    /// <summary>将 Windows 内核 NT 设备路径（如 <c>\Device\HarddiskVolume3\...</c>）转换为盘符或 UNC 路径。</summary>
    internal static string? TryMapNtDevicePath(
        string? ntPath,
        IReadOnlyList<(string Drive, string DevicePrefix)> driveMappings)
    {
        if (string.IsNullOrWhiteSpace(ntPath))
        {
            return null;
        }

        if (ntPath.StartsWith(@"\Device\Mup\", StringComparison.OrdinalIgnoreCase))
        {
            return @"\\" + ntPath[12..];
        }

        if (ntPath.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            return ntPath[4..];
        }

        foreach (var (drive, devicePrefix) in driveMappings)
        {
            if (string.IsNullOrWhiteSpace(drive) || string.IsNullOrWhiteSpace(devicePrefix))
            {
                continue;
            }

            if (ntPath.Equals(devicePrefix, StringComparison.OrdinalIgnoreCase))
            {
                return drive;
            }

            if (ntPath.Length > devicePrefix.Length
                && ntPath.StartsWith(devicePrefix, StringComparison.OrdinalIgnoreCase)
                && ntPath[devicePrefix.Length] == '\\')
            {
                return drive + ntPath[devicePrefix.Length..];
            }
        }

        return null;
    }

    private static IReadOnlyList<(string Drive, string DevicePrefix)> GetWindowsDriveDeviceMappings()
    {
        var mappings = new List<(string Drive, string DevicePrefix)>();
        foreach (var logicalDrive in Directory.GetLogicalDrives())
        {
            var drive = logicalDrive.TrimEnd('\\');
            if (drive.Length != 2 || drive[1] != ':')
            {
                continue;
            }

            var target = TryQueryDosDeviceTarget(drive);
            if (!string.IsNullOrWhiteSpace(target)
                && target.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase))
            {
                mappings.Add((drive, target.TrimEnd('\\')));
            }
        }

        return mappings;
    }

    private static string? TryExpandWindowsSubstPath(string path)
    {
        if (path.Length < 2 || path[1] != ':')
        {
            return null;
        }

        var drive = path[..2];
        var target = TryQueryDosDeviceTarget(drive);
        if (string.IsNullOrWhiteSpace(target) || !target.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            return null;
        }

        var mappedRoot = target[4..].TrimEnd('\\');
        return mappedRoot.Length == 0 ? null : mappedRoot + path[2..];
    }

    private static string? TryQueryDosDeviceTarget(string drive)
    {
        var buffer = new char[1024];
        var length = QueryDosDeviceW(drive, buffer, (uint)buffer.Length);
        if (length == 0)
        {
            return null;
        }

        var end = Array.IndexOf(buffer, '\0', 0, (int)Math.Min(length, (uint)buffer.Length));
        return end > 0 ? new string(buffer, 0, end) : null;
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ErrorAccessDenied = 5;
    private const int ErrorGenFailure = 31;
    private const int ErrorInvalidParameter = 87;
    private const int ErrorInsufficientBuffer = 122;
    private const int ErrorPartialCopy = 299;
    private const int MaxWindowsImagePathCapacity = 32768;
    private const int SystemProcessIdInformationClass = 0x58;
    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);
    private const int StatusInvalidCid = unchecked((int)0xC000000B);
    private const int StatusProcessIsTerminating = unchecked((int)0xC000010A);

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemProcessIdInformation
    {
        public IntPtr ProcessId;
        public UnicodeString ImageName;
    }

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

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint QueryDosDeviceW(
        string lpDeviceName,
        [Out] char[] lpTargetPath,
        uint ucchMax);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int NtQuerySystemInformation(
        int systemInformationClass,
        ref SystemProcessIdInformation systemInformation,
        int systemInformationLength,
        out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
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

    public static ProcessImagePathProbe FromNullablePath(string? path) =>
        string.IsNullOrWhiteSpace(path) ? Unreadable() : Found(path);
}

internal readonly record struct ProcessKillOutcome(bool Succeeded, string? FailureReason)
{
    public static ProcessKillOutcome Terminated() => new(true, null);

    public static ProcessKillOutcome Failed(string? reason) => new(false, reason);
}
