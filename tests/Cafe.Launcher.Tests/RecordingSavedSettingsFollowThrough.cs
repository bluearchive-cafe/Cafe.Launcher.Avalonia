using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Features.Shell;

namespace Cafe.Launcher.Tests;

internal sealed class RecordingSavedSettingsFollowThrough(List<string>? sequence = null) : ISavedSettingsFollowThrough
{
    public Func<Task>? OnComplete { get; init; }

    public int ApplyCount { get; private set; }

    public int CompleteCount { get; private set; }

    public SavedSettingsHandoff Apply(LauncherSettings savedSettings)
    {
        ApplyCount++;
        sequence?.Add("effects");
        return new SavedSettingsHandoff(savedSettings, null);
    }

    public Task CompleteAsync(SavedSettingsHandoff handoff)
    {
        CompleteCount++;
        sequence?.Add("complete");
        return OnComplete?.Invoke() ?? Task.CompletedTask;
    }
}
