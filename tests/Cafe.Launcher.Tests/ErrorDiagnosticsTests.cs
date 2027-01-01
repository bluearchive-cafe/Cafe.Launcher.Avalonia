using System.Net;
using Cafe.Launcher.UI.Features.Diagnostics;

namespace Cafe.Launcher.Tests;

public sealed class ErrorDiagnosticsTests
{
    [Fact]
    public void Description_OnlyIncludesStructuredDiagnosticFields()
    {
        var failure = new HttpRequestException("https://user:password@example.invalid/?access_token=secret",
            new IOException("Cookie: id=secret\nAuthorization: Bearer secret"), HttpStatusCode.Forbidden);
        var details = ErrorDiagnostics.Describe(failure);
        Assert.Contains("HTTP 403", details, StringComparison.Ordinal);
        Assert.Contains("IOException", details, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", details, StringComparison.Ordinal);
        Assert.DoesNotContain("password", details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CopyFeedback_AnEarlierAttemptCannotReplaceMoreRecentSuccess()
    {
        var copy = new CopyFeedback();
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = copy.WriteAsync("first", _ => pending.Task);
        await copy.WriteAsync("second", _ => Task.CompletedTask);
        pending.SetException(new IOException());
        await first;
        Assert.True(copy.Copied);
        Assert.False(copy.Failed);
        await TestWait.UntilAsync(() => !copy.Copied, TimeSpan.FromSeconds(4), "The copy check should reset.");
        await copy.WriteAsync("third", null);
        Assert.True(copy.Failed);
    }
}
