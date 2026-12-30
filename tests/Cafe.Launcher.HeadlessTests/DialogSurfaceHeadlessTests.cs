using Avalonia.Controls.Presenters;

namespace Cafe.Launcher.HeadlessTests;

public sealed class DialogSurfaceHeadlessTests
{
    [AvaloniaFact]
    public void DefaultForm_ShowsBasicChromeOnly()
    {
        var content = new TextBlock { Text = "Decision copy" };
        var surface = new DialogSurface { Content = content };
        var window = new Window { Content = surface };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var basicHead = FindPart<Border>(surface, "PART_BasicHead");
        var panelHead = FindPart<Border>(surface, "PART_PanelHead");
        var closeButton = FindPart<Button>(surface, "PART_CloseButton");
        var scrollViewer = FindPart<ScrollViewer>(surface, "PART_ScrollViewer");
        var scrollContent = Assert.IsType<ContentPresenter>(scrollViewer.Content);
        var directContent = FindPart<ContentPresenter>(surface, "PART_DirectContentPresenter");

        Assert.True(basicHead.IsVisible);
        Assert.False(panelHead.IsVisible);
        Assert.False(closeButton.IsVisible);
        Assert.DoesNotContain(":panel", surface.Classes);
        Assert.True(scrollViewer.IsVisible);
        Assert.False(directContent.IsVisible);
        Assert.Same(content, scrollContent.Content);
        window.Close();
    }

    [AvaloniaFact]
    public void PanelForm_WithCloseCommand_ShowsHeaderChromeAndBindsCommand()
    {
        var closeCommand = new RecorderCommand();
        var content = new TextBlock { Text = "Panel copy" };
        var surface = new DialogSurface
        {
            Form = DialogSurfaceForm.Panel,
            Title = "Session log",
            CloseCommand = closeCommand,
            CloseAutomationName = "Close log viewer",
            Content = content
        };
        var window = new Window { Content = surface };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var panelHead = FindPart<Border>(surface, "PART_PanelHead");
        var basicHead = FindPart<Border>(surface, "PART_BasicHead");
        var closeButton = FindPart<Button>(surface, "PART_CloseButton");
        var scrollViewer = FindPart<ScrollViewer>(surface, "PART_ScrollViewer");
        var scrollContent = FindPart<ContentPresenter>(surface, "PART_ScrollContentPresenter");

        Assert.True(panelHead.IsVisible);
        Assert.Contains(":panel", surface.Classes);
        Assert.False(basicHead.IsVisible);
        Assert.True(closeButton.IsVisible);
        Assert.Same(closeCommand, closeButton.Command);
        Assert.True(scrollViewer.IsVisible);
        Assert.Same(content, scrollContent.Content);

        closeButton.Command!.Execute(null);
        Assert.Equal(1, closeCommand.ExecuteCount);
        window.Close();
    }

    [AvaloniaFact]
    public void PanelForm_WithUseDirectContent_BypassesScrollViewerWhileKeepingHeaderChrome()
    {
        var closeCommand = new RecorderCommand();
        var content = new ListBox();
        var surface = new DialogSurface
        {
            Form = DialogSurfaceForm.Panel,
            Title = "Session log",
            CloseCommand = closeCommand,
            UseDirectContent = true,
            Content = content
        };
        var window = new Window { Content = surface };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var panelHead = FindPart<Border>(surface, "PART_PanelHead");
        var closeButton = FindPart<Button>(surface, "PART_CloseButton");
        var scrollViewer = FindPart<ScrollViewer>(surface, "PART_ScrollViewer");
        var scrollContent = Assert.IsType<ContentPresenter>(scrollViewer.Content);
        var directContent = FindPart<ContentPresenter>(surface, "PART_DirectContentPresenter");

        Assert.True(panelHead.IsVisible);
        Assert.True(closeButton.IsVisible);
        Assert.False(scrollViewer.IsVisible);
        Assert.Null(scrollContent.Content);
        Assert.True(directContent.IsVisible);
        Assert.Same(content, directContent.Content);

        surface.UseDirectContent = false;
        Dispatcher.UIThread.RunJobs();

        Assert.True(scrollViewer.IsVisible);
        Assert.Same(content, scrollContent.Content);
        Assert.False(directContent.IsVisible);
        Assert.Null(directContent.Content);
        window.Close();
    }

    private static T FindPart<T>(DialogSurface surface, string name)
        where T : Control =>
        surface.GetVisualDescendants()
            .OfType<T>()
            .Single(control => ReferenceEquals(control.TemplatedParent, surface) && control.Name == name);
}
