using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>
/// Deep game-runtime module: owns runner selection, availability probing,
/// process start, process tracking, effective prefix/Proton decisions, and the
/// diagnostic snapshot. Runners are declarative <see cref="GameRunnerDefinition"/>
/// specs; every rule lives here, in one place, across launch and status paths.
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
                // A launch boundary returns a diagnostic result rather than
                // throwing availability failures through the UI pipeline.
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

            // Auto selection deliberately stops at the first usable runner.
            // A broken fallback must not block a launch that UMU/native can run.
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
        // Status rows always represent every registered runner. The preferred
        // runner only scopes a configured custom path; it does not hide the
        // fallback status rows from the settings surface.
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
    /// A custom runner path applies only when the user explicitly selected that
    /// runner; auto mode discovers each candidate independently, otherwise a Wine
    /// executable could satisfy UMU's generic version probe (or vice versa) and
    /// the resolver would report the wrong runtime. One rule, everywhere.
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

        // Drain the redirected pipes immediately: an unread pipe would block the game once its
        // buffer fills. Only Wine/UMU launches redirect (see BuildStartInfo).
        if (startInfo.RedirectStandardOutput)
        {
            _ = runnerOutputCapture?.BeginAsync(process.StandardOutput, process.StandardError);
        }

        return new GameProcess(process, runner.Id);
    }

    /// <summary>
    /// 记录兼容前缀的启动前环境预检（P1-D），并返回其中阻断级的发现；没有阻断项时返回 null。
    /// 预检本身出错（报告写不进去、探针读不到）按「没有发现」处理——不能因为一次诊断失败就
    /// 拒绝一次本可成功的启动。原生 Windows 启动没有前缀，跳过。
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
    /// 记录这次启动使用的组合（P1-E）；只记录，不迁移。前缀元数据是诊断增强，写不进去不影响启动。
    /// 原生 Windows 启动没有前缀，跳过。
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
            // Diagnostic only: never let the metadata record change the launch outcome.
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

        // Wine/UMU output is the only place a first-run failure explains itself; native Windows
        // launches stay untouched. Only redirect when a capture sink is wired, otherwise an
        // unread pipe would block the runner once its buffer fills.
        var captureOutput = runnerOutputCapture is not null
            && runner.EnvironmentStyle != GameRuntimeEnvironmentStyle.Native;
        startInfo.RedirectStandardOutput = captureOutput;
        startInfo.RedirectStandardError = captureOutput;

        // P0-B ownership marker: a launcher-private env var that survives UMU/Proton into every
        // process of the game's family, so the Linux running gate can identify it without the
        // kernel-truncated comm (verified to propagate through pressure-vessel; design doc §6).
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

        // Vulkan implicit-layer activation works through Wine/DXVK and UMU without a wrapper.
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
    /// The compatibility prefix a launch targets: the configured path when set,
    /// otherwise the runner-managed default isolated per game and runner.
    /// </summary>
    private string GetEffectivePrefixPath(GameLaunchRequest request, string runnerId, GameRuntimeConfiguration configuration) =>
        string.IsNullOrWhiteSpace(configuration.PrefixPath)
            ? compatibilityPaths.GetDefaultPrefixPath(request.GameId, runnerId)
            : configuration.PrefixPath;

    /// <summary>
    /// The Proton build a launch targets; UMU reports "auto" when it selects a
    /// build itself so the effective choice is never blank in diagnostics.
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
