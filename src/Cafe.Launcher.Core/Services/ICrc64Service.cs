using System;
using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// 目录清单 CRC-64 校验的 Core 内部窄接口；调用方与实现均收回 internal，不进入跨程序集公开面。
/// </summary>
internal interface ICrc64Service
{
    /// <summary>计算文件的 CRC-64 校验值（无符号十进制字符串）。</summary>
    /// <param name="filePath">待校验文件。</param>
    /// <param name="progress">可选进度回调（0–100）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<string> ComputeFileAsync(
        string filePath,
        Action<int>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>计算相同的 CRC-64 校验值，并在整数百分比之外独立上报已读取字节数。</summary>
    Task<string> ComputeFileAsync(string filePath, Action<int>? progress, Action<long, long>? byteProgress, CancellationToken cancellationToken);
}
