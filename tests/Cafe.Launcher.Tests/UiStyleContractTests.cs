using System.Collections.Concurrent;
using System.Xml;

namespace Cafe.Launcher.Tests;

// 核心分部类：定义共享扫描目标（样式/视图文件列表、图标 token）以及
// UiStyleContractTests 各分部共用的横切断言辅助方法。
public sealed partial class UiStyleContractTests
{
    // CrashReportWindow 运行在隔离的崩溃报告进程中，视觉体系使用独立的 Crash.* token 族，
    // 因此刻意排除在主窗口样式契约之外；其余所有顶层 View 均由下方逻辑自动发现。
    private static readonly HashSet<string> ExemptViewFiles =
    [
        "Views/CrashReportWindow.axaml"
    ];

    private static readonly string[] StyleFiles =
        ["Views/MainWindow.Styles.axaml", .. FindXamlFiles("Views/Styles", SearchOption.AllDirectories)];

    private static readonly string[] ViewFiles = FindXamlFiles("Views", SearchOption.TopDirectoryOnly)
        .Except(StyleFiles, StringComparer.Ordinal)
        .Except(ExemptViewFiles, StringComparer.Ordinal)
        .ToArray();

    [Fact]
    public void ScanTargets_CoverEveryTopLevelViewFile()
    {
        // 新增顶层 View 必须自动进入扫描域；只有专用崩溃窗口可
        // 显式豁免。扫描目标从磁盘发现，避免手写白名单随拆分漂移。
        var actualViews = FindXamlFiles("Views", SearchOption.TopDirectoryOnly);
        var declared = ViewFiles
            .Concat(StyleFiles)
            .ToHashSet(StringComparer.Ordinal);
        var undeclared = actualViews
            .Where(relative => !declared.Contains(relative) && !ExemptViewFiles.Contains(relative))
            .ToArray();

        Assert.Empty(undeclared);
        Assert.Contains("Views/MainWindow.axaml", ViewFiles);
        Assert.Contains("Views/MainWindow.Styles.axaml", StyleFiles);
    }

    private static string[] FindXamlFiles(string relativeDirectory, SearchOption searchOption)
    {
        // 产品 XAML 归 UI 工程：扫描域与声明表都按 UI 工程相对路径写（与搬迁前同名）。
        var projectRoot = TestRepository.PresentationPath;
        // 反向失效保护：宿主里再出现同名标记目录，说明搬迁被回退或有新文件放错了程序集。
        Assert.False(
            Directory.Exists(TestRepository.InHost(relativeDirectory)),
            $"{relativeDirectory} 又出现在宿主工程：产品 XAML 应全部归 Cafe.Launcher.UI。");
        return Directory
            .GetFiles(TestRepository.FromPresentationRoot(relativeDirectory), "*.axaml", searchOption)
            .Select(path => Path.GetRelativePath(projectRoot, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// 适用于视图与可复用控件的完整产品 XAML 扫描域。
    /// 返回按序排列的工程相对路径，保证诊断输出在不同机器上保持稳定。
    /// </summary>
    private static string[] ProjectMarkupFiles() =>
    [
        .. FindXamlFiles("Views", SearchOption.AllDirectories),
        .. FindXamlFiles("Controls", SearchOption.AllDirectories)
    ];

    private static readonly HashSet<string> IconTokens =
    [
        "{StaticResource Launcher.Icon.Sm}",
        "{StaticResource Launcher.Icon.Md}",
        "{StaticResource Launcher.Icon.Lg}",
        "{StaticResource Launcher.Icon.Xl}",
        "{StaticResource Launcher.Icon.Xxl}"
    ];

    private static IReadOnlyList<string> FindFixedEnglishLiterals(
        XDocument document,
        string source)
    {
        HashSet<string> userFacingAttributes = new(StringComparer.Ordinal)
        {
            "AutomationProperties.Name",
            "CancelText",
            "CloseToolTip",
            "Content",
            "ConfirmText",
            "Description",
            "Header",
            "Message",
            "OffContent",
            "OnContent",
            "PlaceholderText",
            "Text",
            "Title",
            "ToolTip.Tip"
        };
        XNamespace designNamespace = "http://schemas.microsoft.com/expression/blend/2008";

        return (document.Root?.DescendantsAndSelf() ?? [])
            .Where(element => element.Name.Namespace != designNamespace)
            .SelectMany(element =>
                element.Attributes()
                    .Where(attribute => attribute.Name.Namespace != designNamespace)
                    .Where(attribute => userFacingAttributes.Contains(attribute.Name.LocalName))
                    .Where(attribute => !attribute.Value.TrimStart().StartsWith('{'))
                    .Where(attribute => attribute.Value.Any(char.IsAsciiLetter))
                    .Select(attribute =>
                        $"{source}:{((IXmlLineInfo)attribute).LineNumber} "
                        + $"{attribute.Name.LocalName}=\"{attribute.Value}\"")
                    .Concat(
                        element.Name.LocalName is "TextBlock" or "Button" or "MenuItem"
                            ? element.Nodes()
                                .OfType<XText>()
                                .Where(node => !string.IsNullOrWhiteSpace(node.Value))
                                .Where(node => node.Value.Any(char.IsAsciiLetter))
                                .Select(node =>
                                    $"{source}:{((IXmlLineInfo)node).LineNumber} "
                                    + node.Value.Trim())
                            : []))
            .ToList();
    }

    private static readonly ConcurrentDictionary<string, XDocument> XamlCache = new(StringComparer.Ordinal);

    private static XDocument LoadPresentationXaml(string relativePath) =>
        XamlCache.GetOrAdd("ui:" + relativePath, _ => XDocument.Load(TestRepository.FromPresentationRoot(relativePath)));

    private static XDocument LoadHostXaml(string relativePath) =>
        XamlCache.GetOrAdd("host:" + relativePath, _ => XDocument.Load(TestRepository.FromHostRoot(relativePath)));

    private static string? GetLocalAttribute(XElement element, string localName) =>
        element.Attributes().SingleOrDefault(a => a.Name.LocalName == localName)?.Value;

    private static string ReadThemeBrushColor(XDocument document, string theme, string key)
    {
        const string avaloniaNamespace = "https://github.com/avaloniaui";
        var xKey = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");
        var brush = document
            .Descendants(XName.Get("SolidColorBrush", avaloniaNamespace))
            .Single(element =>
                element.Attribute(xKey)?.Value == key
                && element
                    .Ancestors(XName.Get("ResourceDictionary", avaloniaNamespace))
                    .Any(ancestor => ancestor.Attribute(xKey)?.Value == theme));
        return brush.Attribute("Color")?.Value
            ?? throw new InvalidOperationException($"'{key}' declares no Color in the {theme} theme.");
    }

    [GeneratedRegex("#[0-9A-Fa-f]{6,8}", RegexOptions.CultureInvariant)]
    private static partial Regex DirectColorRegex();
}
