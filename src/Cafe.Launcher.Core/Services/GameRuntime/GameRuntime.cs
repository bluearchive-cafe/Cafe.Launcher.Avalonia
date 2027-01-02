using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// 游戏运行时核心模块：统一负责运行器选择、可用性探测、进程启动、进程跟踪、
/// 有效前缀/Proton 决策及诊断快照生成。运行器以声明式 <see cref="GameRunnerDefinition"/>
/// 定义，启动与状态查询共用同一套规则。
/// </summary>
internal sealed class GameRuntime : IGameRuntime
{
    private readonly IReadOnlyList<GameRunnerDefinition> runners;
    private readonly IProcessLauncher processLauncher;
    private readonly IGameProcessTracker processTracker;
    private readonly GameCompatibilityPaths compatibilityPaths;
    private readonly Func<string, string?, string?> locateExecutable;
    private readonly Func<string, string, TimeSpan, CancellationToken, Task<RuntimeProbeResult>> probeVersion;
    private readonly RunnerOutputCapture? runnerOutputCapture;
    private readonly CompatibilityEnvironmentPrecheck? environmentPrecheck;
    private readonly PrefixMetadataStore? prefixMetadata;
    internal string? DeviceOptionPath { get; init; }

    public GameRuntime(
        IEnumerable<GameRunnerDefinition> runners,
        IProcessLauncher processLauncher,
        IGameProcessTracker processTracker,
        GameCompatibilityPaths compatibilityPaths,
        RunnerOutputCapture? runnerOutputCapture = null,
        CompatibilityEnvironmentPrecheck? environmentPrecheck = null,
        PrefixMetadataStore? prefixMetadata = null)
        : this(
            runners,
            processLauncher,
            processTracker,
            compatibilityPaths,
            (name, explicitPath) => ExecutableLocator.FindInPath(name, explicitPath),
            RuntimeVersionProbe.ProbeAsync,
            runnerOutputCapture,
            environmentPrecheck,
            prefixMetadata)
    {
    }

    internal GameRuntime(
        IEnumerable<GameRunnerDefinition> runners,
        IProcessLauncher processLauncher,
        IGameProcessTracker processTracker,
        GameCompatibilityPaths compatibilityPaths,
        Func<string, string?, string?> locateExecutable,
        Func<string, string, TimeSpan, CancellationToken, Task<RuntimeProbeResult>> probeVersion,
        RunnerOutputCapture? runnerOutputCapture = null,
        CompatibilityEnvironmentPrecheck? environmentPrecheck = null,
        PrefixMetadataStore? prefixMetadata = null)
    {
        this.runners = runners.ToArray();
        this.processLauncher = processLauncher;
        this.processTracker = processTracker;
        this.compatibilityPaths = compatibilityPaths;
        this.locateExecutable = locateExecutable;
        this.probeVersion = probeVersion;
        this.runnerOutputCapture = runnerOutputCapture;
        this.environmentPrecheck = environmentPrecheck;
        this.prefixMetadata = prefixMetadata;
    }

    public async Task<GameRuntimeLaunchResult> LaunchAsync(
        GameLaunchRequest request,
        GameRuntimeConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var candidates = new List<GameRuntimeStatusEntry>();
        foreach (var runner in SelectionOrder(configuration.PreferredRunnerId))
        {
            var runnerConfiguration = ForSelectedRunner(configuration, runner.Id);
            GameRunnerAvailability availability;
            try
            {
                availability = await CheckAvailabilityAsync(runner, runnerConfiguration, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // 启动边界返回结构化诊断结果，避免将可用性探测异常直接抛入 UI 流程。
                return new GameRuntimeLaunchResult(
                    Success: false,
                    RunnerId: null,
                    Process: null,
                    Diagnostic: BuildDiagnostic(null, null, request, configuration),
                    Candidates: candidates,
                    Failure: GameRuntimeLaunchFailure.AvailabilityCheckFailed,
                    FailureException: exception);
            }

            candidates.Add(new GameRuntimeStatusEntry(runner.Id, availability));

            // 自动选择刻意在首个可用运行器处停止，
            // 避免损坏的回退项阻断 UMU 或原生模式本可成功的启动。
            if (!runner.IsSupportedPlatform || !availability.Available)
            {
                continue;
            }

            var environmentFailures = TryEnvironmentPrecheck(runner, request, runnerConfiguration);
            if (environmentFailures is not null)
            {
                return new GameRuntimeLaunchResult(
                    Success: false,
                    RunnerId: runner.Id,
                    Process: null,
                    Diagnostic: BuildDiagnostic(runner, availability, request, configuration),
                    Candidates: candidates,
                    Failure: GameRuntimeLaunchFailure.EnvironmentPrecheckFailed,
                    EnvironmentFailures: environmentFailures);
            }

            RecordPrefixMetadata(runner, request, runnerConfiguration, availability);
            cancellationToken.ThrowIfCancellationRequested();

            GameProcess process;
            try
            {
                if (runner.EnvironmentStyle == GameRuntimeEnvironmentStyle.Native && DeviceOptionPath is { } path)
                {
                    await GameDeviceOption.ApplyAsync(path, request.WindowMode, request.WindowSize, cancellationToken)
                        .ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                }
                process = Start(runner, request, runnerConfiguration);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return new GameRuntimeLaunchResult(
                    Success: false,
                    RunnerId: runner.Id,
                    Process: null,
                    Diagnostic: BuildDiagnostic(runner, availability, request, configuration),
                    Candidates: candidates,
                    Failure: GameRuntimeLaunchFailure.StartFailed,
                    FailureException: exception);
            }

            processTracker.Register(process);
            return new GameRuntimeLaunchResult(
                Success: true,
                RunnerId: runner.Id,
                Process: process,
                Diagnostic: BuildDiagnostic(runner, availability, request, configuration),
                Candidates: candidates);
        }

        return new GameRuntimeLaunchResult(
            Success: false,
            RunnerId: null,
            Process: null,
            Diagnostic: BuildDiagnostic(null, null, request, configuration),
            Candidates: candidates,
            Failure: GameRuntimeLaunchFailure.NoRunnerSelected);
    }

    public async Task<IReadOnlyList<GameRuntimeStatusEntry>> GetStatusesAsync(
        GameRuntimeConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var statuses = await CollectStatusesAsync(configuration, cancellationToken)
            .ConfigureAwait(false);
        return statuses
            .Select(status => new GameRuntimeStatusEntry(status.Runner.Id, status.Availability))
            .ToArray();
    }

    private async Task<IReadOnlyList<(GameRunnerDefinition Runner, GameRunnerAvailability Availability)>> CollectStatusesAsync(
        GameRuntimeConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var statuses = new List<(GameRunnerDefinition, GameRunnerAvailability)>(runners.Count);
        // 状态列表始终涵盖全部已注册运行器。首选运行器仅用于限定自定义路径的作用范围，
        // 不会在设置界面隐藏回退运行器的状态行。
        foreach (var runner in runners)
        {
            var runnerConfiguration = ForSelectedRunner(configuration, runner.Id);
            var availability = await CheckAvailabilityAsync(runner, runnerConfiguration, cancellationToken)
                .ConfigureAwait(false);
            statuses.Add((runner, availability));
        }

        return statuses;
    }

    /// <summary>
    /// 自定义运行器路径仅在用户显式指定该运行器时生效；自动模式下每个候选者独立探测，
    /// 避免 Wine 可执行文件通过 UMU 的通用版本探测（或反之）导致解析出错误的运行时。
    /// </summary>
    private static GameRuntimeConfiguration ForSelectedRunner(
        GameRuntimeConfiguration configuration,
        string runnerId) =>
        !string.IsNullOrWhiteSpace(configuration.PreferredRunnerId)
        && string.Equals(configuration.PreferredRunnerId, runnerId, StringComparison.OrdinalIgnoreCase)
            ? configuration
            : configuration with { RunnerPath = null };

    private IEnumerable<GameRunnerDefinition> SelectionOrder(string? preferredRunnerId)
    {
        if (string.IsNullOrWhiteSpace(preferredRunnerId))
        {
            return runners;
        }

        return runners.Where(runner =>
            string.Equals(runner.Id, preferredRunnerId, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<GameRunnerAvailability> CheckAvailabilityAsync(
        GameRunnerDefinition runner,
        GameRuntimeConfiguration configuration,
        CancellationToken cancellationToken)
    {
        if (!runner.IsSupportedPlatform)
        {
            return new GameRunnerAvailability(
                GameRunnerAvailabilityStatus.Unsupported,
                Message: $"{runner.DisplayName} requires {runner.RequiredPlatformName}.");
        }

        if (runner.ExecutableName is null)
        {
            return new GameRunnerAvailability(GameRunnerAvailabilityStatus.Available);
        }

        var executablePath = locateExecutable(runner.ExecutableName, configuration.RunnerPath);
        if (executablePath is null)
        {
            return new GameRunnerAvailability(
                GameRunnerAvailabilityStatus.NotFound,
                Message: configuration.RunnerPath is null
                    ? $"{runner.ExecutableName} was not found on PATH."
                    : $"{runner.ExecutableName} was not found at the configured path: {configuration.RunnerPath}");
        }

        var probeResult = await probeVersion(
                executablePath,
                runner.VersionArgument,
                RuntimeVersionProbe.DefaultTimeout,
                cancellationToken)
            .ConfigureAwait(false);
        if (!probeResult.Succeeded || string.IsNullOrWhiteSpace(probeResult.Version))
        {
            return new GameRunnerAvailability(
                GameRunnerAvailabilityStatus.Broken,
                ExecutablePath: executablePath,
                Message: $"{runner.ExecutableName} exists but did not respond to its version probe.",
                TechnicalDetail: probeResult.Describe(executablePath, runner.VersionArgument));
        }

        return new GameRunnerAvailability(
            GameRunnerAvailabilityStatus.Available,
            Version: probeResult.Version,
            ExecutablePath: executablePath);
    }

    private GameProcess Start(
        GameRunnerDefinition runner,
        GameLaunchRequest request,
        GameRuntimeConfiguration configuration)
    {
        var executable = runner.ExecutableName is null
            ? request.ExecutablePath
            : locateExecutable(runner.ExecutableName, configuration.RunnerPath)
                ?? throw new InvalidOperationException(
                    $"{runner.ExecutableName} was not found. Install {runner.DisplayName} or configure its path.");

        var startInfo = BuildStartInfo(runner, executable, request, configuration);
        var process = processLauncher.Start(startInfo)
            ?? throw new InvalidOperationException(StartFailureMessage(runner));

        // 立即消费重定向管道：若缓冲区写满且无人读取，游戏进程会被阻塞。
        // 仅 Wine/UMU 启动会开启重定向（见 BuildStartInfo）。
        if (startInfo.RedirectStandardOutput)
        {
            _ = runnerOutputCapture?.BeginAsync(process.StandardOutput, process.StandardError);
        }

        return new GameProcess(process, runner.Id);
    }

    /// <summary>
    /// 执行兼容前缀的启动前环境预检，并返回其中阻断级的发现；没有阻断项时返回 null。
    /// 预检本身出错（报告无法写入、探针无法读取）按无发现处理，避免诊断失败阻断本可成功的启动。
    /// 原生 Windows 启动无前缀，直接跳过。
    /// </summary>
    private IReadOnlyList<GameEnvironmentFailure>? TryEnvironmentPrecheck(
        GameRunnerDefinition runner,
        GameLaunchRequest request,
        GameRuntimeConfiguration configuration)
    {
        if (environmentPrecheck is null || runner.EnvironmentStyle == GameRuntimeEnvironmentStyle.Native)
        {
            return null;
        }

        try
        {
            var report = environmentPrecheck.Check(GetEffectivePrefixPath(request, runner.Id, configuration));
            List<GameEnvironmentFailure> failures = report.Findings
                .Where(finding => finding.Severity == CompatibilityFindingSeverity.Error)
                .Select(finding => new GameEnvironmentFailure(finding.Code, finding.Detail))
                .ToList();
            return failures.Count == 0 ? null : failures;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// 记录本次启动使用的前缀与运行器组合；仅记录不迁移。前缀元数据属于诊断增强，
    /// 写入失败不影响启动。原生 Windows 启动无前缀，直接跳过。
    /// </summary>
    private void RecordPrefixMetadata(
        GameRunnerDefinition runner,
        GameLaunchRequest request,
        GameRuntimeConfiguration configuration,
        GameRunnerAvailability availability)
    {
        if (prefixMetadata is null || runner.EnvironmentStyle == GameRuntimeEnvironmentStyle.Native)
        {
            return;
        }

        try
        {
            prefixMetadata.Record(
                GetEffectivePrefixPath(request, runner.Id, configuration),
                request.GameId,
                runner.Id,
                availability.Version,
                GetEffectiveProtonPath(runner.Id, configuration));
        }
        catch (Exception)
        {
            // 仅用于诊断：记录元数据失败不得影响启动结果。
        }
    }

    private ProcessStartInfo BuildStartInfo(
        GameRunnerDefinition runner,
        string executable,
        GameLaunchRequest request,
        GameRuntimeConfiguration configuration)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = request.WorkingDirectory,
            UseShellExecute = false
        };

        // Wine/UMU 的标准输出往往是首次运行失败的唯一排查线索；原生 Windows 启动保持不变。
        // 仅在接入输出捕获器时开启重定向，防止无人读取的管道填满后阻塞运行器。
        var captureOutput = runnerOutputCapture is not null
            && runner.EnvironmentStyle != GameRuntimeEnvironmentStyle.Native;
        startInfo.RedirectStandardOutput = captureOutput;
        startInfo.RedirectStandardError = captureOutput;

        // 归属标记：启动器私有环境变量，可穿透 UMU/Proton（含 pressure-vessel）传递到游戏进程族，
        // 使 Linux 运行检测无需依赖被内核截断的 comm 名称即可识别进程归属。
        startInfo.Environment[UnixGameProcessMatcher.OwnershipMarkerKey] = request.GameId;

        if (runner.ExecutableName is not null)
        {
            startInfo.ArgumentList.Add(request.ExecutablePath);
        }

        foreach (var argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        switch (runner.EnvironmentStyle)
        {
            case GameRuntimeEnvironmentStyle.Native:
                break;
            case GameRuntimeEnvironmentStyle.Wine:
                startInfo.Environment["WINEPREFIX"] = GetEffectivePrefixPath(request, runner.Id, configuration)!;
                break;
            case GameRuntimeEnvironmentStyle.Umu:
                startInfo.Environment["GAMEID"] = request.GameId;
                startInfo.Environment["WINEPREFIX"] = GetEffectivePrefixPath(request, runner.Id, configuration)!;
                if (!string.IsNullOrWhiteSpace(configuration.ProtonPath))
                {
                    startInfo.Environment["PROTONPATH"] = configuration.ProtonPath;
                }

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(runner), runner.EnvironmentStyle, null);
        }

        // Vulkan 隐式层激活可直接作用于 Wine/DXVK 与 UMU，无需额外包装命令。
        if (OperatingSystem.IsLinux()
            && runner.EnvironmentStyle != GameRuntimeEnvironmentStyle.Native
            && configuration.EnableMangoHud)
        {
            startInfo.Environment["MANGOHUD"] = "1";
        }

        return startInfo;
    }

    private static string StartFailureMessage(GameRunnerDefinition runner) =>
        runner.EnvironmentStyle == GameRuntimeEnvironmentStyle.Native
            ? "Failed to start game."
            : $"Failed to start {runner.DisplayName}.";

    /// <summary>
    /// 本次启动使用的兼容前缀路径：已配置时使用配置值，否则使用按游戏与运行器隔离的默认受管路径。
    /// </summary>
    private string GetEffectivePrefixPath(GameLaunchRequest request, string runnerId, GameRuntimeConfiguration configuration) =>
        string.IsNullOrWhiteSpace(configuration.PrefixPath)
            ? compatibilityPaths.GetDefaultPrefixPath(request.GameId, runnerId)
            : configuration.PrefixPath;

    /// <summary>
    /// 本次启动使用的 Proton 构建路径；UMU 自动选择构建时返回 "auto"，确保诊断信息中不留空。
    /// </summary>
    private static string? GetEffectiveProtonPath(string runnerId, GameRuntimeConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration.ProtonPath))
        {
            return string.Equals(runnerId, "umu", StringComparison.Ordinal) ? "auto" : null;
        }

        return configuration.ProtonPath;
    }

    private GameRuntimeDiagnosticSnapshot BuildDiagnostic(
        GameRunnerDefinition? runner,
        GameRunnerAvailability? availability,
        GameLaunchRequest request,
        GameRuntimeConfiguration configuration) =>
        new(
            RunnerId: runner?.Id ?? "",
            RunnerVersion: availability?.Version,
            RunnerExecutable: availability?.ExecutablePath,
            PrefixPath: runner is null || runner.EnvironmentStyle == GameRuntimeEnvironmentStyle.Native
                ? null
                : GetEffectivePrefixPath(request, runner.Id, configuration),
            ProtonPath: runner is null ? null : GetEffectiveProtonPath(runner.Id, configuration),
            GameId: request.GameId,
            GameExecutable: request.ExecutablePath,
            WorkingDirectory: request.WorkingDirectory);
}
