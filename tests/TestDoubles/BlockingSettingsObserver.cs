using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.Testing;

internal sealed class BlockingSettingsObserver(SettingsEditor? editor = null) : ISavedSettingsObserver
{
    private int applications;

    public SettingsEditor Editor { get; } = editor ?? new SettingsEditor();

    public TaskCompletionSource ApplyEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource ReleaseApply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task OnSettingsPersistedAsync(LauncherSettings persisted, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Increment(ref applications) == 1)
        {
            ApplyEntered.SetResult();
            await ReleaseApply.Task;
        }

        cancellationToken.ThrowIfCancellationRequested();
        await ((ISavedSettingsObserver)Editor).OnSettingsPersistedAsync(persisted, cancellationToken);
    }
}
