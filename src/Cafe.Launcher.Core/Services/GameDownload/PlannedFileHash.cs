using System;
using System.IO;

namespace Cafe.Launcher.Core.Services.GameDownload;

/// <summary>
/// 规划阶段为健康文件预先计算好的内容哈希，以及计算时记录的文件大小与最后写入时间。
/// 安装阶段仅在文件仍与该见证信息一致时复用哈希，若文件在规划后被修改则重新读取校验，
/// 从而在保留修复自愈能力的同时避免对未改动文件重复全量读取。
/// </summary>
internal readonly record struct PlannedFileHash(string Hash, long Length, DateTime LastWriteUtc)
{
    /// <summary>捕获 <paramref name="filePath"/> 当前的文件大小与最后写入时间见证。</summary>
    public static PlannedFileHash Capture(string filePath, string hash)
    {
        var info = new FileInfo(filePath);
        return new PlannedFileHash(hash, info.Length, info.LastWriteTimeUtc);
    }

    /// <summary>检查 <paramref name="filePath"/> 是否仍与计算哈希时的状态一致。</summary>
    public bool Matches(string filePath)
    {
        var info = new FileInfo(filePath);
        return info.Exists
            && info.Length == Length
            && info.LastWriteTimeUtc == LastWriteUtc;
    }
}
