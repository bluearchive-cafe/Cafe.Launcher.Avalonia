using Avalonia.Headless.XUnit;
using Cafe.Launcher.UI.Helpers;

namespace Cafe.Launcher.HeadlessTests;

public sealed class DispatcherCarouselTimerTests
{
    [AvaloniaFact]
    public async Task Start_WhenRestartedOffUiThread_ThrowsAndPreservesExistingTimer()
    {
        var timer = new DispatcherCarouselTimer();
        var interval = TimeSpan.FromHours(1);
        timer.Start(interval, static () => { });
        try
        {
            await Task.Run(() =>
                Assert.Throws<InvalidOperationException>(() => timer.Start(interval, static () => { })));
            Assert.True(timer.IsRunning);
        }
        finally
        {
            timer.Stop();
        }
    }
}
