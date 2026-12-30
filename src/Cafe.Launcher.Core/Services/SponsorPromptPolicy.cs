using System;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services;

/// <summary>赞助弹窗自动提示的本地持久化状态。</summary>
public sealed record SponsorPromptState(
    bool DismissedPermanently,
    int PromptCount,
    DateTimeOffset? LastPromptedAtUtc)
{
    public static SponsorPromptState Empty { get; } = new(false, 0, null);
}

/// <summary>
/// 赞助弹窗自动弹出的纯判定规则：
/// 累计启动游戏满 5 次或累计游玩满 3 小时后触发；
/// 「稍后再说」冷却 30 天，累计自动弹出最多 3 次；
/// 点击「前往赞助」或「不再提醒」后永久静默。
/// </summary>
public static class SponsorPromptPolicy
{
    public const int MinSessions = 5;
    public const long MinPlayTimeSeconds = 3 * 3600;
    public const int MaxAutoPrompts = 3;
    public static readonly TimeSpan Cooldown = TimeSpan.FromDays(30);

    public static bool ShouldAutoPrompt(
        ActivityData activity,
        SponsorPromptState state,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(state);

        if (state.DismissedPermanently || state.PromptCount >= MaxAutoPrompts)
        {
            return false;
        }

        if (activity.Sessions < MinSessions && activity.Seconds < MinPlayTimeSeconds)
        {
            return false;
        }

        if (state.LastPromptedAtUtc is { } lastPromptedAtUtc && nowUtc - lastPromptedAtUtc < Cooldown)
        {
            return false;
        }

        return true;
    }
}
