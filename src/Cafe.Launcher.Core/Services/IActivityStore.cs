using System;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// <c>activity.json</c> 的唯一持久化入口：串行化读改写队列、30 天区间裁剪与原子写盘。
/// </summary>
public interface IActivityStore
{
    /// <summary>读取本地活动数据；若发现超出 30 天保留窗口的区间则裁剪并写回。读取失败或文件损坏时返回 <c>null</c>。</summary>
    Task<ActivityData?> ReadAsync(DateTime localNow);

    /// <summary>串行化执行一次读-改-写并落盘。读取损坏或写盘失败时返回 <c>null</c>。</summary>
    Task<ActivityData?> UpdateAsync(DateTime localNow, Func<ActivityData, ActivityData> change);

    /// <summary>清空本地活动数据并覆盖写入空白记录。写盘失败时返回 <c>null</c>。</summary>
    Task<ActivityData?> ResetAsync(DateTime localNow);

    /// <summary>等待当前已入队的全部活动读写操作完成。</summary>
    Task FlushAsync();
}
