using System;
using System.Collections.Generic;
using System.Linq;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.UI.Services.GameRuntime;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>将启动与校验结果格式化为状态文案和本地诊断信息。</summary>
internal sealed class GameLaunchResultFormatter(LocalizationService localizer)
{
    public readonly record struct Feedback(string Message, string LaunchCheck, string Diagnostic, Exception? DiagnosticException = null);

    public Feedback Format(GameLaunchResult result) => result switch
    {
        GameLaunchResult.Rejected rejected => ForBlockedLaunch(FormatRejection(rejected.State)),
        GameLaunchResult.TargetUnavailable target => ForBlockedLaunch(FormatTargetFailure(target)),
        GameLaunchResult.ValidationFailed failed => ForBlockedLaunch(FormatValidation(failed.Validation)),
        GameLaunchResult.RuntimeThrew thrown => FormatException(thrown.Validation, thrown.Exception,
            $"{localizer.T(LocalizationKeys.GameRuntimeRunner)}: {thrown.PreferredRunnerId ?? localizer.T(LocalizationKeys.GameRuntimeRunnerAuto)}{Environment.NewLine}" +
            $"{localizer.T(LocalizationKeys.Executable)}: {thrown.Request.ExecutablePath}{Environment.NewLine}" +
            $"{localizer.T(LocalizationKeys.Path)}: {thrown.Request.WorkingDirectory}"),
        GameLaunchResult.RuntimeCompleted completed => FormatRuntimeOutcome(completed),
        _ => throw new ArgumentOutOfRangeException(nameof(result))
    };

    private Feedback FormatRuntimeOutcome(GameLaunchResult.RuntimeCompleted completed)
    {
        var outcome = completed.Outcome;
        if (outcome.Success)
        {
            var message = localizer.T(LocalizationKeys.GameProcessStarted);
            return new Feedback(message, FormatValidation(completed.Validation),
                WithDiagnostic(message, BuildLaunchContext(outcome, completed.Request)));
        }

        if (outcome.Failure == GameRuntimeLaunchFailure.EnvironmentPrecheckFailed
            && outcome.EnvironmentFailures is { Count: > 0 } environmentFailures)
        {
            return ForBlockedLaunch(BuildEnvironmentFailureMessage(environmentFailures),
                BuildLaunchContext(outcome, completed.Request));
        }

        if (outcome.FailureException is { } exception)
        {
            return FormatException(completed.Validation, exception, BuildLaunchContext(outcome, completed.Request));
        }

        return ForBlockedLaunch(
            BuildRunnerSelectionMessage(outcome, completed.PreferredRunnerId),
            BuildRunnerSelectionFailure(outcome, completed.PreferredRunnerId));
    }

    private Feedback FormatException(
        ManifestValidationResult validation, Exception exception, string context)
    {
        var message = localizer.T(LocalizationKeys.GameLaunchErrorReason);
        return new Feedback(message, FormatValidation(validation),
            WithDiagnostic(message, $"{context}{Environment.NewLine}{ErrorDiagnostics.Describe(exception)}"), exception);
    }

    // 可复制内容只取枚举、数值和异常类型。运行器输出、路径和任意异常消息不进入剪贴板。
    internal static string DescribeFailure(GameLaunchResult result) => result switch
    {
        GameLaunchResult.RuntimeThrew thrown => ErrorDiagnostics.Describe(thrown.Exception),
        GameLaunchResult.RuntimeCompleted { Outcome: var outcome } => string.Join(Environment.NewLine,
            new[] { outcome.Failure.ToString() }
                .Concat(outcome.Candidates.Select(c => $"Runner: {c.Availability.Status}"))
                .Concat(outcome.EnvironmentFailures?.Select(f => f.Code.ToString()) ?? [])
                .Concat(outcome.FailureException is { } exception ? [ErrorDiagnostics.Describe(exception)] : [])),
        GameLaunchResult.Rejected rejected => $"Rejected: {rejected.State}",
        GameLaunchResult.TargetUnavailable target => $"Target: {target.Status}",
        GameLaunchResult.ValidationFailed failed => $"Validation: {failed.Validation.Status}",
        _ => result.GetType().Name
    };

    private static Feedback ForBlockedLaunch(string message, string? detail = null) =>
        new(message, message, WithDiagnostic(message, detail));

    private static string WithDiagnostic(string message, string? detail) =>
        string.IsNullOrWhiteSpace(detail) || string.Equals(message, detail, StringComparison.Ordinal)
            ? message
            : $"{message}{Environment.NewLine}{detail}";

    private string FormatRejection(LauncherRuntimeState state) => localizer.T(state switch
    {
        LauncherRuntimeState.BelowLowestVersion => LocalizationKeys.GameBelowLowestVersion,
        LauncherRuntimeState.Corrupted => LocalizationKeys.GameCorruptedInstallationState,
        LauncherRuntimeState.IoFailure => LocalizationKeys.GameInstallationStateReadFailed,
        LauncherRuntimeState.RemoteUnavailable => LocalizationKeys.GameRemoteStateUnavailable,
        LauncherRuntimeState.UpdateAvailable => LocalizationKeys.UpdateAvailable,
        _ => LocalizationKeys.GameNotInstalled
    });

    private string FormatTargetFailure(GameLaunchResult.TargetUnavailable target) => target.Status switch
    {
        GameLaunchTargetStatus.ExecutableNameInvalid => localizer.T(LocalizationKeys.GameExecutableNameInvalid),
        GameLaunchTargetStatus.ExecutableMissing => localizer.F(LocalizationKeys.GameExecutableMissing, target.ExpectedExecutablePath),
        _ => localizer.T(LocalizationKeys.GameExecutableNameEmpty)
    };

    private string FormatValidation(ManifestValidationResult validation) => validation.Status switch
    {
        ManifestValidationStatus.Skipped => localizer.T(LocalizationKeys.LaunchCheckSkipped),
        ManifestValidationStatus.Passed => localizer.T(LocalizationKeys.ManifestValidationPassed),
        ManifestValidationStatus.RemoteUnavailable => localizer.T(LocalizationKeys.LaunchCheckRemoteUnavailable),
        ManifestValidationStatus.LocalMetadataMissing => localizer.T(LocalizationKeys.LocalManifestMetadataMissing),
        ManifestValidationStatus.LocalManifestMissing => localizer.F(LocalizationKeys.LocalManifestMissing, validation.ManifestPath),
        ManifestValidationStatus.LocalManifestUnreadable => localizer.F(LocalizationKeys.LocalManifestUnreadable, validation.ManifestPath),
        ManifestValidationStatus.FilesDamaged => localizer.F(LocalizationKeys.ManifestValidationFailed,
            validation.MissingFileCount, validation.SizeMismatchFileCount),
        _ => throw new ArgumentOutOfRangeException(nameof(validation))
    };

    /// <summary>
    /// 将环境预检中的阻断级发现转换为可操作文案。只有 Error 级发现会进入此处，
    /// 三种类别覆盖了全部已知输入，末行兜底仅用于防御未知类别。
    /// </summary>
    private string BuildEnvironmentFailureMessage(IReadOnlyList<GameEnvironmentFailure> failures)
    {
        var lines = failures.Select(failure => localizer.F(
            failure.Code switch
            {
                CompatibilityFindingCode.SymlinksUnsupported => LocalizationKeys.GameRuntimeEnvironmentSymlinksUnsupported,
                CompatibilityFindingCode.MountNoExec => LocalizationKeys.GameRuntimeEnvironmentMountNoExec,
                _ => LocalizationKeys.GameRuntimeEnvironmentPrefixNotWritable
            },
            failure.Path));
        return string.Join(Environment.NewLine, lines);
    }

    private string BuildLaunchContext(GameRuntimeLaunchResult launchResult, GameLaunchRequest request)
    {
        var runnerLine = string.IsNullOrWhiteSpace(launchResult.RunnerId)
            ? $"{localizer.T(LocalizationKeys.GameRuntimeRunner)}: {localizer.T(LocalizationKeys.GameRuntimeRunnerAuto)}"
            : $"{localizer.T(LocalizationKeys.GameRuntimeRunner)}: {launchResult.RunnerId}";
        var candidates = launchResult.Candidates.Count == 0
            ? ""
            : Environment.NewLine + string.Join(
                Environment.NewLine,
                launchResult.Candidates.Select(candidate =>
                    $"- {candidate.RunnerId}: {AvailabilityReason(candidate.Availability)}"));
        return runnerLine + candidates + Environment.NewLine +
            $"{localizer.T(LocalizationKeys.Executable)}: {request.ExecutablePath}{Environment.NewLine}" +
            $"{localizer.T(LocalizationKeys.Path)}: {request.WorkingDirectory}{Environment.NewLine}" +
            launchResult.Diagnostic.Describe();
    }

    /// <summary>
    /// 生成未进入任何运行器即失败时的用户可见原因：若已固定运行器则报告该运行器，
    /// 否则优先报告首个缺失或损坏的候选运行器（可操作），再回退到首个候选（通常为不支持的平台），
    /// 避免仅给出笼统的启动失败提示。
    /// </summary>
    private string BuildRunnerSelectionMessage(
        GameRuntimeLaunchResult launchResult,
        string? preferredRunnerId)
    {
        var candidate = SelectExplainingCandidate(launchResult, preferredRunnerId);
        var runnerName = GameRuntimeRunnerDisplay.RunnerName(
            localizer,
            candidate?.RunnerId ?? preferredRunnerId);
        var status = candidate is null
            ? localizer.T(LocalizationKeys.Unknown)
            : GameRuntimeRunnerDisplay.Status(localizer, candidate.Availability.Status);
        return localizer.F(LocalizationKeys.GameRuntimeNoRunnerAvailable, runnerName, status);
    }

    private static GameRuntimeStatusEntry? SelectExplainingCandidate(
        GameRuntimeLaunchResult launchResult,
        string? preferredRunnerId)
    {
        if (!string.IsNullOrWhiteSpace(preferredRunnerId))
        {
            return launchResult.Candidates.FirstOrDefault(candidate =>
                string.Equals(candidate.RunnerId, preferredRunnerId, StringComparison.OrdinalIgnoreCase));
        }

        return launchResult.Candidates.FirstOrDefault(candidate =>
                   candidate.Availability.Status is GameRunnerAvailabilityStatus.NotFound
                       or GameRunnerAvailabilityStatus.Broken)
               ?? launchResult.Candidates.FirstOrDefault();
    }

    private string BuildRunnerSelectionFailure(
        GameRuntimeLaunchResult launchResult,
        string? preferredRunnerId)
    {
        if (!string.IsNullOrWhiteSpace(preferredRunnerId))
        {
            if (launchResult.Candidates.Count == 0)
            {
                return $"{localizer.T(LocalizationKeys.GameRuntimeRunner)}: {preferredRunnerId}{Environment.NewLine}" +
                    localizer.T(LocalizationKeys.Unknown);
            }

            var candidate = launchResult.Candidates[0];
            return $"{localizer.T(LocalizationKeys.GameRuntimeRunner)}: {preferredRunnerId}{Environment.NewLine}" +
                $"{candidate.RunnerId}: {AvailabilityReason(candidate.Availability)}";
        }

        if (launchResult.Candidates.Count == 0)
        {
            return $"{localizer.T(LocalizationKeys.GameRuntimeRunner)}: {localizer.T(LocalizationKeys.GameRuntimeRunnerAuto)}{Environment.NewLine}" +
                localizer.T(LocalizationKeys.Unknown);
        }

        var details = string.Join(
            Environment.NewLine,
            launchResult.Candidates.Select(candidate =>
                $"- {candidate.RunnerId}: {AvailabilityReason(candidate.Availability)}"));
        return $"{localizer.T(LocalizationKeys.GameRuntimeRunner)}: {localizer.T(LocalizationKeys.GameRuntimeRunnerAuto)}{Environment.NewLine}{details}";
    }

    private string AvailabilityReason(GameRunnerAvailability availability) =>
        string.IsNullOrWhiteSpace(availability.Message)
            ? localizer.T(LocalizationKeys.Unknown)
            : string.IsNullOrWhiteSpace(availability.TechnicalDetail)
                ? availability.Message
                : $"{availability.Message}{Environment.NewLine}{availability.TechnicalDetail}";
}
