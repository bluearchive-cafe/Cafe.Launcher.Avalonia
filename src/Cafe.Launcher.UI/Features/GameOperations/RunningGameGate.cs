using System;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.UI.Features.GameOperations;

/// <summary>
/// 卸载与下载共用同一进程家族判据（ADR-032）。扫描只返回拦截原因，展示时按操作选择文案。
/// </summary>
internal static class RunningGameGate
{
    public static GameOperationResult FormatFailure(
        GameProcessBlock block, LocalizationService localizer, LocalizationKeys runningMessageKey) =>
        GameOperationOutcomes.Failed(block switch
        {
            GameProcessBlock.ScanUnavailable => localizer.T(LocalizationKeys.GameProcessScanUnavailable),
            GameProcessBlock.Running running => localizer.F(runningMessageKey, GameProcessNames.DescribeForDisplay(running.Names)),
            _ => throw new ArgumentOutOfRangeException(nameof(block))
        }, GameOperationErrorCode.GameRunning);
}
