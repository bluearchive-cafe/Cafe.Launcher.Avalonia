using System.Threading.Tasks;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// 文件与目录选择器抽象，使 ViewModel 通过组合根注入服务而不直接依赖窗口层。
/// 返回所选单个条目的本地文件系统路径；当对话框被取消或当前未关联拥有窗口的存储提供程序时返回 <see langword="null"/>。
/// </summary>
internal interface IFilePickerService
{
    /// <summary>选择单个文件夹，可选从 <paramref name="startLocation"/> 指定的位置打开。</summary>
    Task<string?> PickFolderAsync(string title, string? startLocation = null);

    /// <summary>
    /// 选择单个本地背景图片（png/jpg/jpeg/bmp/webp）或视频（mp4/mkv/webm），
    /// 并使用本地化的 <paramref name="fileTypeName"/> 作为组合文件筛选器名称。
    /// </summary>
    Task<string?> PickBackgroundFileAsync(string title, string fileTypeName);
}
