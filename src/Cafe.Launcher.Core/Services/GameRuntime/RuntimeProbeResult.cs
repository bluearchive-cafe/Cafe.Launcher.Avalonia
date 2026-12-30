using System;
using System.Collections.Generic;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>运行时版本探测未能得到有效版本的原因。</summary>
public enum RuntimeProbeFailureKind
{
    None,
    ProcessStartFailed,
    NonZeroExit,
    TimedOut,
    EmptyOutput
}

/// <summary>
/// 运行时健康探测的结构化结果。诊断信息保留退出码与捕获输出，而不是将所有失败都折叠为 <c>null</c>。
/// </summary>
public sealed record RuntimeProbeResult(
    RuntimeProbeFailureKind FailureKind,
    string? Version = null,
    int? ExitCode = null,
    string StandardOutput = "",
    string StandardError = "",
    string? ErrorMessage = null)
{
    public bool Succeeded => FailureKind == RuntimeProbeFailureKind.None;

    public static RuntimeProbeResult Success(
        string version,
        int exitCode,
        string standardOutput,
        string standardError) =>
        new(
            RuntimeProbeFailureKind.None,
            version,
            exitCode,
            standardOutput,
            standardError);

    public string Describe(string executablePath, string versionArgument)
    {
        var lines = new List<string>
        {
            $"Command: \"{executablePath}\" {versionArgument}",
            $"Failure: {FailureKind}"
        };
        if (ExitCode is not null)
        {
            lines.Add($"ExitCode: {ExitCode.Value}");
        }

        DiagnosticLines.Optional(lines, "StandardOutput", StandardOutput?.Trim());
        DiagnosticLines.Optional(lines, "StandardError", StandardError?.Trim());
        DiagnosticLines.Optional(lines, "Error", ErrorMessage);

        return string.Join(Environment.NewLine, lines);
    }
}
