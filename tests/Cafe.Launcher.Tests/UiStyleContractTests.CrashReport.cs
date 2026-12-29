using System.Xml.Linq;
using Cafe.Launcher.Testing;

namespace Cafe.Launcher.Tests;

// CrashReportWindow 自带 token 族（隔离报告进程，主 App 资源字典可能不可用），
// 因此在共享令牌纪律之外。保留族内无孤儿令牌守卫，避免声明后无人消费的死资源。
public sealed partial class UiStyleContractTests
{
    private const string CrashReportView = "Views/CrashReportWindow.axaml";

    [Fact]
    public void CrashReportTokens_AreEveryDeclaredTokenConsumed()
    {
        var document = XDocument.Load(TestRepository.FromPresentationRoot(CrashReportView));
        var declared = DeclaredCrashTokenKeys(document);
        var referenced = document
            .Descendants()
            .SelectMany(element => element.Attributes())
            .SelectMany(attribute => CrashTokenReferences(attribute.Value))
            .ToHashSet(StringComparer.Ordinal);

        // 反空转基线：族里今天有 24 个条目（内含颜色主题字典），扫到零个即扫描失效。
        Assert.True(declared.Count >= 20, $"Crash.* token family shrank unexpectedly: {declared.Count} declared.");
        Assert.Equal([], declared.Where(key => !referenced.Contains(key)).Order(StringComparer.Ordinal));
    }

    private static HashSet<string> DeclaredCrashTokenKeys(XDocument document)
    {
        var xKey = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");
        return document
            .Descendants()
            .Select(element => element.Attribute(xKey)?.Value)
            .Where(key => key?.StartsWith("Crash.", StringComparison.Ordinal) == true)
            .Select(key => key!)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static IEnumerable<string> CrashTokenReferences(string attributeValue)
    {
        const string staticPrefix = "{StaticResource ";
        const string dynamicPrefix = "{DynamicResource ";
        if (!attributeValue.StartsWith('{') || !attributeValue.EndsWith('}'))
        {
            yield break;
        }

        var prefix = attributeValue.StartsWith(staticPrefix, StringComparison.Ordinal)
            ? staticPrefix
            : attributeValue.StartsWith(dynamicPrefix, StringComparison.Ordinal)
                ? dynamicPrefix
                : null;
        if (prefix is null)
        {
            yield break;
        }

        var key = attributeValue[prefix.Length..^1];
        if (key.StartsWith("Crash.", StringComparison.Ordinal))
        {
            yield return key;
        }
    }
}
