using System.Collections.Generic;

namespace Cafe.Launcher.Core.Services.Diagnostics;

/// <summary>
/// 提供崩溃报告快照的存放目录定位契约。日志导出器通过该接口获取崩溃报告位置，
/// 使导出归档按类型复用存储侧的目录策略而非依赖命名约定——存储侧新增崩溃目录时，
/// 导出逻辑只需通过同一实现自动感知，无需手工维护重复列表。
/// </summary>
public interface ICrashReportLocator
{
    /// <summary>返回指定用户数据根目录下所有可能存放崩溃报告的目录路径。</summary>
    IEnumerable<string> GetCrashReportDirectories(string userDataRoot);
}
