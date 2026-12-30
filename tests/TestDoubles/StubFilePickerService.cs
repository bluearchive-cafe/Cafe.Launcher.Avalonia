using System;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.Testing;

/// <summary>
/// <see cref="IFilePickerService"/> 的测试替身。可通过各操作的委托配置模拟选中的路径；
/// 未配置委托时模拟取消对话框（返回 null）。
/// </summary>
public sealed class StubFilePickerService : IFilePickerService
{
    public Func<string, string?, Task<string?>>? FolderPicker { get; set; }

    public Func<string, string, Task<string?>>? BackgroundFilePicker { get; set; }

    public Task<string?> PickFolderAsync(string title, string? startLocation = null) =>
        FolderPicker?.Invoke(title, startLocation) ?? Task.FromResult<string?>(null);

    public Task<string?> PickBackgroundFileAsync(string title, string fileTypeName) =>
        BackgroundFilePicker?.Invoke(title, fileTypeName) ?? Task.FromResult<string?>(null);
}
