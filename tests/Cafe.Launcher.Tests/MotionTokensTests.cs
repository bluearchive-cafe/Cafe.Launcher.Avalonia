namespace Cafe.Launcher.Tests;

public sealed class MotionTokensTests
{
    [Fact]
    public void Defaults_ExposeSharedDurationsForMotionConsumers()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(100), MotionTokens.Short2Duration);
        Assert.Equal(TimeSpan.FromMilliseconds(150), MotionTokens.Short3Duration);
        Assert.Equal(TimeSpan.FromMilliseconds(200), MotionTokens.Short4Duration);
        Assert.Equal(TimeSpan.FromMilliseconds(250), MotionTokens.Medium1Duration);
        Assert.Equal(TimeSpan.FromMilliseconds(350), MotionTokens.Medium3Duration);
    }
}
