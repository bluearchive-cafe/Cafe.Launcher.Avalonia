namespace Cafe.Launcher.HeadlessTests;

public sealed class HeadlessSmokeTests
{
    [AvaloniaFact]
    public void Window_WhenShown_AttachesContentToVisualTree()
    {
        var text = new TextBlock { Text = "headless" };
        var window = new Window { Content = text };

        window.Show();

        Assert.Same(window, TopLevel.GetTopLevel(text));
        window.Close();
    }

    [AvaloniaFact]
    public void MainWindow_WhenCreated_CanInstantiate()
    {
        // 无 DI 的无头测试中 DataContext 按设计为 null，此处仅验证窗口外壳可无异常实例化。
        var window = new MainWindow();
        window.Show();

        Assert.NotNull(window);
        Assert.NotNull(window.Content);

        window.Close();
    }

    [AvaloniaFact]
    public void MainWindow_WhenShown_IsVisible()
    {
        var window = new MainWindow();
        window.Show();

        Assert.True(window.IsVisible);

        window.Close();
    }
}
