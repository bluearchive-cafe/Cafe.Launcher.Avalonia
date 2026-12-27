using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Cafe.Launcher.UI.Controls.VideoBackground;
using Cafe.Launcher.UI.Constants;
using Avalonia.Platform;
using Avalonia.Threading;
using Cafe.Launcher.UI.Features.Settings;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.UI.ViewModels;

internal partial class BackgroundViewModel
{
    /// <summary>返回当前设置是否指向一个存在的自定义壁纸目录。</summary>
    internal static bool HasCustomWallpaperFolder(LauncherSettings settings) =>
        settings.BackgroundSource == BackgroundSources.Custom
        && Directory.Exists(settings.CustomBackgroundPath);

    public async Task UpdateBackgroundImageAsync(
        LauncherSettings settings,
        LauncherStatusSnapshot? snapshot,
        CancellationToken cancellationToken,
        bool cycle = false)
    {
        var loadGeneration = Interlocked.Increment(ref backgroundLoadGeneration);
        // 入口快照：解码与 lastDecodeTarget 记录共用同一份窗口尺寸，中途 resize
        // 不会让“已记录目标”与“位图实际解码目标”脱节（由重解码路径兜底）。
        var decodeSize = GetPhysicalSize();
        var decodeTarget = BackgroundImageDecoder.GetTargetBox(decodeSize);

        ApplyBackgroundPresentation(settings);
        CanCycleWallpaper = HasCustomWallpaperFolder(settings);

        // 文件夹只负责选出一个具体文件；此后的类型识别、指纹、加载和回退与手动选择共用。
        var customFilePath = settings.BackgroundSource == BackgroundSources.Custom
            ? await ResolveCustomBackgroundFileAsync(settings.CustomBackgroundPath, cycle, cancellationToken)
            : null;
        cancellationToken.ThrowIfCancellationRequested();
        if (disposed || loadGeneration != Volatile.Read(ref backgroundLoadGeneration))
        {
            return;
        }

        // 来源与解码目标均未变化时跳过整条「缓存校验 + 解码 + 交叉淡化 + 取色」
        // 管线：此前每次刷新（启动、保存设置、每个游戏操作完成后）都会重解码
        // 壁纸并重放交叉淡化与主题取色，用户可感知卡顿。文件夹先随机选图，
        // 与手动选择命中同一文件时同样复用；遥源失败回落仍会重试。
        var sourceKey = ResolveStableBackgroundSourceKey(settings, snapshot, customFilePath);
        // 目标比较只对「按目标解码」的来源有意义。内置图的解码不看目标
        // （`LoadBundledBackground` 原生解码：该图没有更大的一档可解），重解码永远产出同一张
        // 位图，所以对它比较目标只会判出「白解一遍」——构造点早于窗口 Attach，构造期记下的
        // 目标必然与首次刷新算出的不同（实测兜底 1920×1080 → 2400×1350 vs 实际 1300×754 → 1625×943）。
        var targetDecidesReuse = settings.BackgroundSource != BackgroundSources.Bundled
            && !VideoBackgroundRuntime.IsVideoFile(customFilePath);
        if (sourceKey is not null
            && sourceKey == lastBackgroundSourceKey
            && (!targetDecidesReuse || decodeTarget == lastDecodeTarget)
            && BackgroundImageSource is not null)
        {
            // A previous fallback may already be the bundled bitmap requested now.
            // Reuse the pixels while clearing the warning for this successful choice.
            var isFirstBundledReuse = !hasAppliedSelection
                && settings.BackgroundSource == BackgroundSources.Bundled;
            if (settings.BackgroundSource == BackgroundSources.Bundled)
                HasBackgroundLoadFailure = false;
            RememberBackgroundSelection(settings);
            // 冷启动直用构造期内置图时，若已落盘的是「壁纸取色」或处于 12/8 彩蛋期，
            // 仍须以当前实际显示的内置壁纸同步一次取色，避免跨日重启沿用旧日色板。
            if (isFirstBundledReuse
                && (settings.ThemeColorMode == ThemeColorModes.Wallpaper || isDecemberEighthEasterEggActive()))
            {
                wallpaperChanged(settings);
            }
            return;
        }

        var videoPath = VideoBackgroundRuntime.IsVideoFile(customFilePath)
                        && File.Exists(customFilePath)
            ? customFilePath
            : null;
        if (videoPath is not null)
        {
            // Keep the bundled image underneath playback. Start the cover/first-frame request
            // before notifying palette consumers so they await this selection's image once.
            var (fallback, _) = await LoadBundledImageAsync(cancellationToken);
            if (TrySetBackgroundImage(fallback, settings, loadGeneration, null, decodeTarget,
                    currentFilePath: customFilePath, notifyPalette: false))
            {
                lastBackgroundSourceKey = sourceKey;
                videoThumbnails.Request(videoPath, sourceKey);
                wallpaperChanged(settings);
            }
            return;
        }

        switch (settings.BackgroundSource)
        {
            case BackgroundSources.Remote:
                var bgImg = snapshot?.Remote.BaseConfig?.LauncherBackgroundImg;
                var crc64 = snapshot?.Remote.BaseConfig?.LauncherBackgroundImgCrc64;
                if (!string.IsNullOrWhiteSpace(bgImg) && !string.IsNullOrWhiteSpace(crc64))
                {
                    try
                    {
                        var cachedPath = await remoteImageStore.GetCachedPathAsync(crc64, cancellationToken)
                            ?? await remoteImageStore.CacheImageAsync(bgImg, crc64, cancellationToken);
                        cancellationToken.ThrowIfCancellationRequested();
                        // 远端背景图可能很大；解码放线程池，避免续体回到 UI 线程后卡帧。
                        var remoteImage = await Task.Run(() => imageLoader(cachedPath, decodeSize));
                        BitmapLifetime.ThrowIfCancellationRequested(remoteImage, cancellationToken);
                        if (TrySetBackgroundImage(
                                remoteImage,
                                settings,
                                loadGeneration,
                                cachedPath,
                                decodeTarget,
                                currentLocation: bgImg))
                        {
                            lastBackgroundSourceKey = sourceKey;
                        }

                        return;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        _ = diagnostics.MessageAsync(
                            "Background",
                            $"Remote background image download failed\nurl: {bgImg}\ncrc64: {crc64}\nexception: {ex.Message}",
                            CancellationToken.None);
                    }
                }
                break;

            case BackgroundSources.Custom:
                if (!string.IsNullOrWhiteSpace(customFilePath))
                {
                    var customImage = await LoadCustomBackgroundImageAsync(
                        customFilePath,
                        decodeSize,
                        cancellationToken);
                    if (customImage is not null)
                    {
                        BitmapLifetime.ThrowIfCancellationRequested(customImage, cancellationToken);
                        if (TrySetBackgroundImage(
                                customImage,
                                settings,
                                loadGeneration,
                                customFilePath,
                                decodeTarget,
                                currentFilePath: customFilePath))
                        {
                            lastBackgroundSourceKey = sourceKey;
                        }

                        return;
                    }
                }
                break;
        }

        cancellationToken.ThrowIfCancellationRequested();
        // 内置图与远端图同为全屏大图：解码同样放线程池，避免默认壁纸下每次
        // 回落都在 UI 线程重解码整图。
        var (bundled, bundledAsset) = await LoadBundledImageAsync(cancellationToken);
        var applied = TrySetBackgroundImage(
            bundled,
            settings,
            loadGeneration,
            decodedPath: null,
            decodeTarget,
            isFallback: settings.BackgroundSource == BackgroundSources.Remote
                || (settings.BackgroundSource == BackgroundSources.Custom
                    && !string.IsNullOrWhiteSpace(settings.CustomBackgroundPath)),
            currentFilePath: customFilePath);
        if (applied && settings.BackgroundSource == BackgroundSources.Bundled)
        {
            // 仅当内置图是用户选择的来源（而非遥源/自定义失败回落）时才记录：
            // 回落保持 key 为空，下次刷新仍会重试原来源。
            lastBackgroundSourceKey = FormatBundledSourceKey(bundledAsset);
        }
    }

    /// <summary>
    /// 稳定来源的可跳过标识：相同标识 + 相同解码目标即可复用现有壁纸。
    /// 自定义来源使用已解析的具体文件；遥源配置缺失时返回 null（永不跳过）。
    /// </summary>
    private string? ResolveStableBackgroundSourceKey(
        LauncherSettings settings,
        LauncherStatusSnapshot? snapshot,
        string? customFilePath)
    {
        switch (settings.BackgroundSource)
        {
            case BackgroundSources.Remote:
                var bgImg = snapshot?.Remote.BaseConfig?.LauncherBackgroundImg;
                var crc64 = snapshot?.Remote.BaseConfig?.LauncherBackgroundImgCrc64;
                return string.IsNullOrWhiteSpace(bgImg) || string.IsNullOrWhiteSpace(crc64)
                    ? null
                    : $"{BackgroundSources.Remote}|{bgImg}|{crc64}";
            case BackgroundSources.Custom:
                // 两种选择方式均以具体文件的路径 + 内容指纹（长度 + 最后写入时间）
                // 为标识；用户覆盖原文件时路径不变，仅凭路径会误复用旧图。
                return TryGetCustomFileFingerprint(customFilePath, out var fingerprint)
                    ? $"{BackgroundSources.Custom}|{customFilePath}|{fingerprint}"
                    : null;
            default:
                return GetBundledSourceKey();
        }
    }

    /// <summary>仅对存在的「文件」来源给出内容指纹；目录或不可读时返回 false（不参与跳过）。</summary>
    private static bool TryGetCustomFileFingerprint(string? path, out string fingerprint)
    {
        fingerprint = string.Empty;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        try
        {
            var info = new FileInfo(path);
            fingerprint = $"{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            return true;
        }
        catch (Exception ex) when (StorageFailure.IsRecoverable(ex))
        {
            // File.Exists 与读取属性之间存在被占用/收回权限的窗口；读不到指纹
            // 就当来源不稳定，走完整重载管线。
            return false;
        }
    }

    private void OnPhysicalSizeChanged()
    {
        if (disposed)
        {
            return;
        }

        resizeReloadRefresh.Run(ResizeReloadDebounce, ReloadAtNewSizeAsync);
    }

    private async Task ReloadAtNewSizeAsync(CancellationToken cancellationToken)
    {
        if (disposed
            || cancellationToken.IsCancellationRequested
            || windowMetrics is null
            || currentDecodedImagePath is null)
        {
            return;
        }

        var decodeSize = GetPhysicalSize();
        var target = BackgroundImageDecoder.GetTargetBox(decodeSize);
        if (target.Width <= lastDecodeTarget.Width * SignificantGrowRatio
            && target.Height <= lastDecodeTarget.Height * SignificantGrowRatio)
        {
            return;
        }

        // 只重解码当前已解析到的具体文件，不重放完整来源解析。这样文件夹壁纸不会因
        // resize / DPI 变化重新随机选图，远端来源也不会重复进入缓存与下载链路。
        var decodedPath = currentDecodedImagePath;
        var sourceGeneration = Volatile.Read(ref backgroundLoadGeneration);
        IImage? reloaded;
        try
        {
            reloaded = await Task.Run(() => imageLoader(decodedPath, decodeSize), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            await diagnostics.MessageAsync(
                "Background",
                $"Background image resize reload failed\npath: {decodedPath}\nexception: {ex.Message}",
                CancellationToken.None);
            return;
        }

        if (reloaded is null)
        {
            return;
        }

        if (disposed
            || cancellationToken.IsCancellationRequested
            || sourceGeneration != Volatile.Read(ref backgroundLoadGeneration)
            || !string.Equals(decodedPath, currentDecodedImagePath, StringComparison.Ordinal))
        {
            (reloaded as IDisposable)?.Dispose();
            return;
        }

        lastDecodeTarget = target;
        ReplaceBackgroundImageAfterResize(reloaded);
    }

    private async Task<string?> ResolveCustomBackgroundFileAsync(string path, bool cycle, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        if (!Directory.Exists(path))
        {
            return path;
        }

        try
        {
            var previous = cycle ? CurrentBackgroundFilePath : null;
            var filePath = await Task.Run(() => ResolveRandomBackgroundFile(path, previous), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (filePath is null)
            {
                await diagnostics.MessageAsync(
                    "Background",
                    $"Custom background folder contains no supported images or videos\npath: {path}",
                    CancellationToken.None);
            }

            return filePath;
        }
        catch (Exception ex) when (StorageFailure.IsRecoverable(ex))
        {
            await diagnostics.MessageAsync("Background",
                $"Custom background folder scan failed\npath: {path}\nexception: {ex.Message}", CancellationToken.None);
            return null;
        }
    }

    private async Task<IImage?> LoadCustomBackgroundImageAsync(string path, PixelSize decodeSize,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(path))
        {
            await diagnostics.MessageAsync("Background", $"Custom background path does not exist\npath: {path}",
                CancellationToken.None);
            return null;
        }

        try
        {
            // 手动文件和随机文件共用一次后台解码及相同的取消释放规则。
            var image = await Task.Run(() => imageLoader(path, decodeSize));
            BitmapLifetime.ThrowIfCancellationRequested(image, cancellationToken);
            return image;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await diagnostics.MessageAsync("Background",
                $"Custom background image load failed\npath: {path}\nexception: {ex.Message}", CancellationToken.None);
            return null;
        }
    }

}
