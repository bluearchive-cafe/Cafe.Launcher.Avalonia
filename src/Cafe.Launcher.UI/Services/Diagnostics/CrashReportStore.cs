using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.Core;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Services.Diagnostics;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.UI.Services.Diagnostics;

/// <summary>同步持久化可安全分享的崩溃快照，供独立崩溃报告进程读取。</summary>
public sealed class CrashReportStore : ICrashReportLocator
{
    internal const int RetainedReportCount = 10;
    internal static readonly TimeSpan RetentionAge = TimeSpan.FromDays(30);

    private readonly string primaryDirectory;
    private readonly string fallbackDirectory;
    private readonly LauncherBuildIdentity? buildIdentity;

    /// <summary>用户数据根目录不可写时回退使用的临时目录。</summary>
    public static string DefaultFallbackDirectory => Path.Combine(
        Path.GetTempPath(),
        LauncherDataRoot.TempFolderName,
        LauncherDataRoot.CrashReportsFolderName);

    /// <summary>
    /// 初始化崩溃快照存储。生产环境显式传入 <see cref="DefaultFallbackDirectory"/>；
    /// 测试通常省略回退目录，使其与主快照目录一致。
    /// </summary>
    /// <param name="dataRoot">启动器用户数据根目录，决定主快照存储目录。</param>
    /// <param name="fallbackDirectory">主目录不可写时的回退目录；为 <see langword="null"/> 时使用主快照目录。</param>
    /// <param name="buildIdentity">宿主注入的构建标识，用于填充崩溃报告中的版本与提交信息。</param>
    public CrashReportStore(
        LauncherDataRoot dataRoot,
        string? fallbackDirectory = null,
        LauncherBuildIdentity? buildIdentity = null)
    {
        ArgumentNullException.ThrowIfNull(dataRoot);
        this.primaryDirectory = dataRoot.CrashReportsDirectory;
        this.fallbackDirectory = Path.GetFullPath(fallbackDirectory ?? this.primaryDirectory);
        this.buildIdentity = buildIdentity;
    }

    internal string PrimaryDirectory => primaryDirectory;

    /// <inheritdoc />
    public IEnumerable<string> GetCrashReportDirectories(string userDataRoot)
    {
        yield return new LauncherDataRoot(userDataRoot).CrashReportsDirectory;
        yield return DefaultFallbackDirectory;
    }

    /// <summary>创建并同步写入崩溃快照，主目录不可写时回退至临时目录。</summary>
    public CrashReport Create(CrashOrigin origin, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var source = origin.ToSourceLabel();
        var now = DateTimeOffset.UtcNow;
        var id = string.Create(
            CultureInfo.InvariantCulture,
            $"CR-{now:yyyyMMdd-HHmmss}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(2))}");
        var report = CrashReport.Build(
            id,
            now,
            source,
            $"{RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})",
            exception.GetType().FullName ?? exception.GetType().Name,
            BuildTechnicalDetails(id, now, source, exception),
            buildIdentity);

        Exception? primaryFailure = null;
        try
        {
            return Write(report, primaryDirectory);
        }
        catch (Exception writeException) when (StorageFailure.IsRecoverable(writeException))
        {
            primaryFailure = writeException;
        }

        try
        {
            return Write(report, fallbackDirectory);
        }
        catch (Exception fallbackFailure) when (StorageFailure.IsRecoverable(fallbackFailure))
        {
            throw new AggregateException("Crash snapshot could not be persisted.", primaryFailure, fallbackFailure);
        }
    }

    /// <summary>
    /// 在 <see cref="Create"/> 失败后尝试将内存中的瞬态快照写入回退目录，使独立崩溃报告进程仍能读取文件。
    /// 若回退目录也不可写，则原样返回报告，由调用方在无快照文件的情况下继续报告。
    /// </summary>
    internal CrashReport TryPersistTransient(CrashReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        try
        {
            return Write(report, fallbackDirectory);
        }
        catch (Exception exception) when (StorageFailure.IsRecoverable(exception))
        {
            return report;
        }
    }

    /// <summary>读取由 <see cref="Create"/> 生成的崩溃快照，不依赖应用 DI 容器。</summary>
    public static CrashReport? TryRead(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var fullPath = Path.GetFullPath(path);
            var json = File.ReadAllText(fullPath, Encoding.UTF8);
            var report = JsonSerializer.Deserialize(json, UiStorageJsonContext.Default.CrashReport);
            return report is null ? null : report with { SnapshotPath = fullPath };
        }
        catch (Exception exception) when (exception is IOException
                                           or UnauthorizedAccessException
                                           or JsonException
                                           or NotSupportedException
                                           or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>向主快照旁边的附加日志追加后续异常，避免覆盖或生成多份主快照。</summary>
    public void AppendAdditionalFailure(CrashReport report, CrashOrigin origin, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(exception);

        if (string.IsNullOrWhiteSpace(report.SnapshotPath))
        {
            return;
        }

        try
        {
            var additionalPath = Path.ChangeExtension(report.SnapshotPath, ".additional.log");
            var entry = new StringBuilder()
                .Append("--- ")
                .Append(DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture))
                .Append(" [")
                .Append(origin.ToSourceLabel())
                .AppendLine("] ---")
                .AppendLine(Sanitize(exception.ToString()))
                .ToString();
            File.AppendAllText(additionalPath, entry, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (Exception appendException) when (StorageFailure.IsRecoverable(appendException))
        {
            // 主快照已存在；附加日志写入失败时绝不能触发递归崩溃。
        }
    }

    /// <summary>在后续正常启动时清理过期快照，绝不在崩溃路径上执行。</summary>
    public void CleanupOldReports(DateTimeOffset? now = null)
    {
        PruneDirectory(primaryDirectory, now);
        if (!string.Equals(primaryDirectory, fallbackDirectory, StringComparison.OrdinalIgnoreCase))
        {
            // 主目录不可写期间落盘到回退目录的快照也需要参与过期清理。
            PruneDirectory(fallbackDirectory, now);
        }
    }

    private static void PruneDirectory(string directoryPath, DateTimeOffset? now)
    {
        try
        {
            var directory = new DirectoryInfo(directoryPath);
            if (!directory.Exists)
            {
                return;
            }

            var cutoff = (now ?? DateTimeOffset.Now) - RetentionAge;
            var reports = directory
                .EnumerateFiles("*.json", SearchOption.TopDirectoryOnly)
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .ToList();

            var retained = 0;
            foreach (var report in reports)
            {
                var isExpired = report.LastWriteTimeUtc < cutoff.UtcDateTime;
                if (!isExpired && retained < RetainedReportCount)
                {
                    retained++;
                    continue;
                }

                report.Delete();
                var additionalPath = Path.ChangeExtension(report.FullName, ".additional.log");
                if (File.Exists(additionalPath))
                {
                    File.Delete(additionalPath);
                }
            }
        }
        catch (Exception cleanupException) when (StorageFailure.IsRecoverable(cleanupException))
        {
            // 过期清理仅属维护操作，绝不能阻碍应用启动。
        }
    }

    internal static string Sanitize(string value, string? userProfileOverride = null)
    {
        var userProfile = userProfileOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(userProfile))
        {
            return value;
        }

        return value.Replace(userProfile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
    }

    private static CrashReport Write(CrashReport report, string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{report.Id}.json");
        var persisted = report with { SnapshotPath = path };
        var json = JsonSerializer.Serialize(persisted, UiStorageJsonContext.Default.CrashReport);
        File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return persisted;
    }

    private string BuildTechnicalDetails(
        string id,
        DateTimeOffset occurredAt,
        string source,
        Exception exception)
    {
        var details = new StringBuilder()
            .Append("Crash ID: ").AppendLine(id)
            .Append("Time: ").AppendLine(occurredAt.ToString("O", CultureInfo.InvariantCulture))
            .Append("Version: ").AppendLine(buildIdentity?.LauncherVersion ?? "")
            .Append("Commit: ").AppendLine(buildIdentity?.CommitSha ?? "")
            .Append("OS: ").Append(RuntimeInformation.OSDescription).Append(" (")
            .Append(RuntimeInformation.OSArchitecture).AppendLine(")")
            .Append("Source: ").AppendLine(source)
            .AppendLine()
            .Append(exception)
            .ToString();
        return Sanitize(details);
    }
}
