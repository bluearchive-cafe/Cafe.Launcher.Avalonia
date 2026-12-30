using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Cafe.Launcher.Core.Services.Diagnostics;

/// <summary>
/// 一条统一日志记录，包含头部行以及归属于该条目的全部续行（多行消息正文与异常文本）。
/// </summary>
public sealed record LogRecord(
    string TimestampText,
    DateTimeOffset? Timestamp,
    string SeverityCode,
    string Title,
    IReadOnlyList<string> Lines,
    string FirstLineMessage = "");

/// <summary>
/// 将统一日志的原始文本行按条目分组。Serilog 每条日志写入一行头部
/// （<c>{Timestamp:O} [LEVEL] [Title] message</c>），后续紧跟续行与异常堆栈，
/// 因此任何非头部行均归属于上一条记录。日志查看器与导出过滤器共用此解析逻辑，确保条目边界一致。
/// </summary>
public static partial class LogEntryReader
{
    [GeneratedRegex(
        @"^(\d{4}-\d{2}-\d{2}T[\d:.+-]+) \[(ERR|WRN|INF|VRB|DBG|FTL)\] (?:\[([^\]]+)\] )?(.*)$",
        RegexOptions.CultureInvariant)]
    internal static partial Regex HeaderLineRegex();

    /// <summary>按文件顺序读取日志条目；首个头部行之前的内容将被忽略。</summary>
    public static IEnumerable<LogRecord> Read(IEnumerable<string> lines)
    {
        string? timestampText = null;
        DateTimeOffset? timestamp = null;
        string severityCode = "";
        string title = "";
        string firstLineMessage = "";
        List<string>? entryLines = null;

        foreach (var line in lines)
        {
            var match = HeaderLineRegex().Match(line);
            if (match.Success)
            {
                if (entryLines is not null)
                    yield return new LogRecord(timestampText!, timestamp, severityCode, title, entryLines, firstLineMessage);

                timestampText = match.Groups[1].Value;
                timestamp = TryParseTimestamp(timestampText, out var parsed) ? parsed : null;
                severityCode = match.Groups[2].Value;
                if (match.Groups[3].Success)
                {
                    title = match.Groups[3].Value;
                    firstLineMessage = match.Groups[4].Value;
                    // 旧版本会写出 "[Title] Title\nmessage"，去掉重复的标题前缀。
                    if (string.Equals(firstLineMessage, title, StringComparison.Ordinal))
                    {
                        firstLineMessage = string.Empty;
                    }
                }
                else
                {
                    // 兼容手工写入或旧格式中不带方括号标签的日志行。
                    title = match.Groups[4].Value;
                    firstLineMessage = string.Empty;
                }

                entryLines = [line];
            }
            else if (entryLines is not null)
            {
                entryLines.Add(line);
            }
        }

        if (entryLines is not null)
            yield return new LogRecord(timestampText!, timestamp, severityCode, title, entryLines, firstLineMessage);
    }

    /// <summary>按不变区域性解析 Serilog 写入的往返格式（"O"）时间戳。</summary>
    public static bool TryParseTimestamp(string timestampText, out DateTimeOffset timestamp) =>
        DateTimeOffset.TryParse(
            timestampText,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out timestamp);
}
