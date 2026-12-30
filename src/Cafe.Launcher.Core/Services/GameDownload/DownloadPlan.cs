using System;
using System.Collections.Generic;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services.GameDownload;

/// <summary>
/// 一次下载或修复操作待下载、待删除的文件集合及对应的完整清单，
/// 在清单差异计算与下载执行阶段之间共享。
/// </summary>
internal sealed class DownloadPlan
{
    public string Source { get; set; } = "";

    public List<ManifestFile> NeedDownload { get; set; } = [];

    public List<ManifestFile> NeedDelete { get; set; } = [];

    public List<ManifestFile> ManifestFiles { get; set; } = [];

    /// <summary>
    /// 计划阶段为完好文件计算出的哈希集合，每项附带当时的文件大小与最后写入时间见证。
    /// 安装阶段仅在文件仍与见证匹配时复用哈希，使修复会话在不削弱内容校验的前提下
    /// 避免对未改动文件重复读盘。安装/更新计划基于文件大小做差异比对，因此该集合为空。
    /// </summary>
    public Dictionary<string, PlannedFileHash> PlannedHashes { get; set; } =
        new(StringComparer.Ordinal);
}
