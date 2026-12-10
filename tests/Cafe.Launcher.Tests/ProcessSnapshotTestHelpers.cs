using System.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

/// <summary>Supplies deterministic process metadata for tests that only exercise snapshot enumeration or termination.</summary>
internal static class ProcessSnapshotTestHelpers
{
    internal static IReadOnlyList<string> FindNames(
        IReadOnlyList<string> knownNames,
        Func<Process[]> enumerateProcesses,
        CancellationToken cancellationToken) =>
        ProcessService.FindRunningExeNamesBySnapshot(
            knownNames,
            installDirectory: null,
            enumerateProcesses,
            static _ => ProcessImagePathProbe.Unreadable(),
            static _ => false,
            cancellationToken);

    internal static GameProcessTerminationResult Terminate(
        IReadOnlyList<string> knownNames,
        Func<Process[]> enumerateProcesses,
        Func<Process, ProcessKillOutcome> killProcess,
        int currentProcessId,
        CancellationToken cancellationToken) =>
        ProcessService.TerminateBySnapshot(
            knownNames,
            installDirectory: null,
            enumerateProcesses,
            static _ => ProcessImagePathProbe.Unreadable(),
            static _ => false,
            killProcess,
            currentProcessId,
            cancellationToken);
}
