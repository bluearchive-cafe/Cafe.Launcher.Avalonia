using System;
using System.Diagnostics;
using System.IO;
using Avalonia.Threading;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.UI.Views;

// Compiled only by Test-VideoBackgroundRetention.ps1. Use the real window and player.
internal partial class MainWindow
{
    private void StartVideoRetentionTest(object? sender, EventArgs e)
    {
        Opened -= StartVideoRetentionTest;
        var directory = Environment.GetEnvironmentVariable("CAFE_VIDEO_TEST_OUTPUT");
        var video = Environment.GetEnvironmentVariable("CAFE_VIDEO_TEST_FILE");
        if (directory is null || !File.Exists(video) || configuredViewModel is not { } vm) return;

        var commandPath = Path.Combine(directory, "samples.command");
        var ackPath = Path.Combine(directory, "samples.ack");
        var samples = new StreamWriter(Path.Combine(directory, "samples.csv")) { AutoFlush = true };
        samples.WriteLine("seconds,frames_per_second,player_live,renderer_live,arena_blocks,private_mb,gc_total_memory_mb,gc_committed_mb,process_handles,window_active,playback_paused");
        var process = Process.GetCurrentProcess();
        var clock = Stopwatch.StartNew();
        var previousSeconds = 0d;
        var previousFrames = 0L;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += Sample;
        timer.Start();
        Closed += (_, _) =>
        {
            timer.Stop();
            timer.Tick -= Sample;
            samples.Dispose();
            process.Dispose();
        };

        async void Sample(object? source, EventArgs args)
        {
            var seconds = clock.Elapsed.TotalSeconds;
            var frames = videoBackground?.DiagnosticFrames ?? 0;
            var rate = (frames - previousFrames) / (seconds - previousSeconds);
            previousSeconds = seconds;
            previousFrames = frames;
            var (players, renderers, blocks) = videoBackground?.NativeResourceCounts ?? (0, 0, 0);
            process.Refresh();
            samples.WriteLine(FormattableString.Invariant(
                $"{seconds:F3},{rate:F2},{players},{renderers},{blocks},{process.PrivateMemorySize64 / 1048576d:F2},{GC.GetTotalMemory(false) / 1048576d:F2},{GC.GetGCMemoryInfo().TotalCommittedBytes / 1048576d:F2},{process.HandleCount},{IsActive},{videoBackground?.PlaybackPaused}"));

            if (!File.Exists(commandPath)) return;
            var command = File.ReadAllText(commandPath);
            File.Delete(commandPath);
            var action = command[(command.IndexOf('|', StringComparison.Ordinal) + 1)..];
            switch (action)
            {
                case "release":
                case "recreate":
                    var released = action == "release";
                    var settings = vm.Settings.Editor.Current;
                    settings.BackgroundSource = released ? BackgroundSources.Bundled : BackgroundSources.Custom;
                    settings.CustomBackgroundPath = released ? "" : video;
                    await vm.Settings.PendingAppearancePreview.WaitAsync(TimeSpan.FromSeconds(30));
                    break;
                case "save":
                    await vm.Settings.SaveSettingsCommand.ExecuteAsync(null);
                    break;
                case "discard":
                    await vm.Settings.DiscardChangesAsync();
                    break;
                case "gc":
                    GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                    GC.WaitForPendingFinalizers();
                    GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                    break;
                case "close":
                    Close();
                    return;
                default:
                    throw new InvalidOperationException($"Unknown video test command {command}");
            }
            File.WriteAllText(ackPath, command);
        }
    }
}
