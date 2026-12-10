using Cafe.Launcher.Services;

namespace Cafe.Launcher.Tests;

public sealed class ShutdownDeferralTests
{
    [Fact]
    public void ShouldCancelRequest_AfterDeferralBeforeCommit_ReturnsTrue()
    {
        var deferral = new ShutdownDeferral();

        deferral.Defer();

        Assert.True(deferral.ShouldCancelRequest);
    }

    [Fact]
    public void ShouldCancelRequest_AfterCommit_ReturnsFalse()
    {
        var deferral = new ShutdownDeferral();
        deferral.Defer();

        deferral.Commit();

        Assert.False(deferral.ShouldCancelRequest);
    }

    [Fact]
    public void IsCommitted_BeforeAndAfterCommit_ReflectsCommittedState()
    {
        var deferral = new ShutdownDeferral();
        Assert.False(deferral.IsCommitted);

        deferral.Defer();
        Assert.False(deferral.IsCommitted);

        deferral.Commit();
        Assert.True(deferral.IsCommitted);
    }
}
