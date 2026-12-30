using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// 基于窗口实现的 <see cref="IFilePickerService"/>。活动窗口在构造时挂载（并在关闭时卸载），
/// 确保单例服务不会持有已关闭窗口的引用。未挂载存储提供程序时（如无头测试），选择器返回 <see langword="null"/>。
/// </summary>
internal sealed class WindowFilePickerService : IFilePickerService
{
    private static readonly string[] BackgroundFilePatterns =
        ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp", "*.mp4", "*.mkv", "*.webm"];

    private readonly object attachLock = new();
    private TopLevel? owner;

    /// <summary>注册用于处理文件/文件夹选择请求的窗口。</summary>
    public void Attach(TopLevel topLevel)
    {
        lock (attachLock)
        {
            owner = topLevel;
        }
    }

    /// <summary>窗口关闭时移除其注册。</summary>
    public void Detach(TopLevel topLevel)
    {
        lock (attachLock)
        {
            if (ReferenceEquals(owner, topLevel))
            {
                owner = null;
            }
        }
    }

    public async Task<string?> PickFolderAsync(string title, string? startLocation = null)
    {
        var storage = StorageProvider;
        if (storage is null || !storage.CanPickFolder)
        {
            return null;
        }

        var start = string.IsNullOrWhiteSpace(startLocation)
            ? null
            : await storage.TryGetFolderFromPathAsync(startLocation).ConfigureAwait(true);

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = start
        });

        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string?> PickBackgroundFileAsync(string title, string fileTypeName)
    {
        var storage = StorageProvider;
        if (storage is null || !storage.CanOpen)
        {
            return null;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new List<FilePickerFileType>
            {
                new(fileTypeName)
                {
                    Patterns = BackgroundFilePatterns,
                }
            }
        });

        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    private IStorageProvider? StorageProvider
    {
        get
        {
            lock (attachLock)
            {
                return owner?.StorageProvider;
            }
        }
    }
}
