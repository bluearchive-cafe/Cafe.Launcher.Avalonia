using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Material.Icons;

namespace Cafe.Launcher.UI.Features.Diagnostics;

/// <summary>每个复制目标独立计时；列表回收、重新打开或连续复制都不能让旧操作改写新状态。</summary>
internal sealed partial class CopyFeedback : ObservableObject
{
    private long attempt;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Icon))] private bool copied;
    [ObservableProperty] private bool failed;
    public MaterialIconKind Icon => Copied ? MaterialIconKind.Check : MaterialIconKind.ContentCopy;

    public void Reset()
    {
        attempt++;
        Copied = Failed = false;
    }

    public async Task WriteAsync(string text, Func<string, Task>? writeText)
    {
        Reset();
        var current = attempt;
        if (writeText is null || string.IsNullOrEmpty(text))
        {
            Failed = true;
            return;
        }
        try { await writeText(text); }
        catch (Exception)
        {
            if (current == attempt) Failed = true;
            return;
        }
        if (current != attempt) return;
        Copied = true;
        _ = RestoreAsync(current);
    }

    private async Task RestoreAsync(long current)
    {
        await Task.Delay(TimeSpan.FromSeconds(2));
        if (current == attempt) Copied = false;
    }
}
