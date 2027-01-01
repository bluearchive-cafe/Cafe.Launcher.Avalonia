using System;
using System.IO;
using System.Text;
using Avalonia.Platform;

namespace Cafe.Launcher.UI.Services;

/// <summary>
/// 设置向导内嵌的协议正文。两份文档在仓库根目录维护，这里只负责从 Avalonia 资源读取并拼接。
/// </summary>
internal static class AgreementDocuments
{
    private const string TermsUri = "avares://Cafe.Launcher.UI/Assets/Legal/TERMS.md";
    private const string PrivacyUri = "avares://Cafe.Launcher.UI/Assets/Legal/PRIVACY.md";

    private static readonly Lazy<Content> combined = new(LoadCombined);

    /// <summary>
    /// 一次读取的结果。<see cref="IsAvailable"/> 为 <see langword="false"/> 时正文未加载成功，调用方
    /// 必须让同意门禁保持锁定，避免用「标题 + 错误串」的短回退文本意外满足阅读判定。
    /// </summary>
    internal readonly record struct Content(string Markdown, string? LoadError)
    {
        public bool IsAvailable => LoadError is null;
    }

    public static Content Load() => combined.Value;

    private static Content LoadCombined()
    {
        try
        {
            var terms = Read(TermsUri);
            var privacy = Read(PrivacyUri);
            return new Content(
                new StringBuilder(terms.Length + privacy.Length + 8)
                    .Append(terms.TrimEnd())
                    .Append("\n\n---\n\n")
                    .Append(privacy.TrimStart())
                    .ToString(),
                null);
        }
        catch (Exception exception) when (exception is IOException
            or FileNotFoundException
            or ArgumentException
            or InvalidOperationException)
        {
            // 标题由调用方本地化；回退正文只显示安全的诊断字段。
            // InvalidOperationException 覆盖 Avalonia 未初始化（无 IAssetLoader）的宿主，
            // 资源基座缺失与资源文件缺失一样只能降级，不能让向导启动失败。
            return new Content(string.Empty, ErrorDiagnostics.Describe(exception));
        }
    }

    private static string Read(string uri)
    {
        using var stream = AssetLoader.Open(new Uri(uri));
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
