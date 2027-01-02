namespace Cafe.Launcher.Tests;

public sealed class ResourcePanelItemPresentationTests
{
    [Theory]
    [InlineData("--", "--")]
    [InlineData("1", "--")]
    [InlineData("--", "1")]
    [InlineData("", "1")]
    [InlineData("1", " ")]
    public void MissingVersion_IsUnknownAndSelectable(string official, string localized)
    {
        var item = new ResourcePanelItem(ResourcePanelResourceCodes.Text)
        {
            OfficialVersion = official,
            LocalizedVersion = localized,
            Status = ResourcePanelItem.CompareVersions(official, localized)
        };
        Assert.False(item.IsVersionAligned);
        Assert.Equal(ResourcePanelItemStatus.Unknown, item.Status);
        Assert.Equal("HelpCircleOutline", item.StatusIconKind);
        Assert.True(item.IsOperable);
    }

    [Fact]
    public void StatusChange_UpdatesIconAndOperability()
    {
        var item = new ResourcePanelItem(ResourcePanelResourceCodes.Text);
        var reported = new List<string?>();
        item.PropertyChanged += (_, e) => reported.Add(e.PropertyName);
        Assert.False(item.IsOperable);
        item.Status = ResourcePanelItemStatus.Ready;
        Assert.Contains(nameof(ResourcePanelItem.IsOperable), reported);
        Assert.Contains(nameof(ResourcePanelItem.StatusIconKind), reported);
        Assert.Equal("CheckCircle", item.StatusIconKind);
        Assert.True(item.IsOperable);
        item.Status = ResourcePanelItemStatus.Failed;
        Assert.False(item.IsOperable);
    }
}
