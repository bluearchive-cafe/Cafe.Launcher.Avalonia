namespace Cafe.Launcher.HeadlessTests;

internal class HeadlessWindowHost(Window window) : IDisposable
{
    public Window Window { get; } = window;

    public void Dispose() => Window.Close();
}

internal sealed class HeadlessWindowHost<TContent>(Window window, TContent content)
    : HeadlessWindowHost(window)
{
    public TContent Content { get; } = content;
}
