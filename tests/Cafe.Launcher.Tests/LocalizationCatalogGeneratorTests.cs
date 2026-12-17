using System.Diagnostics;

namespace Cafe.Launcher.Tests;

public sealed class LocalizationCatalogGeneratorTests
{
    [Theory]
    [InlineData("missing")]
    [InlineData("extra")]
    [InlineData("empty")]
    [InlineData("duplicate")]
    [InlineData("format")]
    [InlineData("xaml")]
    [InlineData("xaml-invalid")]
    [InlineData("malformed-format")]
    public async Task Generate_InvalidInput_FailsBeforeProducingACatalog(string defect)
    {
        using var directory = TestDirectory.Create();
        var resources = directory.Sub("Resources");
        Directory.CreateDirectory(resources);
        foreach (var suffix in new[] { "", ".ja", ".zh-Hans", ".zh-Hant" })
        {
            var entries = new List<XElement> { Entry("save", "Save {0}") };
            if (suffix == ".ja")
            {
                switch (defect)
                {
                    case "missing": entries.Clear(); break;
                    case "extra": entries.Add(Entry("extra", "Extra")); break;
                    case "empty": entries[0] = Entry("save", ""); break;
                    case "duplicate": entries.Add(Entry("save", "Duplicate")); break;
                    case "format": entries[0] = Entry("save", "Save {1}"); break;
                    case "malformed-format": entries[0] = Entry("save", "Save {0"); break;
                }
            }
            new XDocument(new XElement("root", entries)).Save(Path.Combine(resources, $"LauncherStrings{suffix}.resx"));
        }
        var output = directory.Sub("UI");
        Directory.CreateDirectory(Path.Combine(output, "Constants"));
        Directory.CreateDirectory(Path.Combine(output, "Resources"));
        File.WriteAllText(Path.Combine(output, "Test.axaml"), defect.StartsWith("xaml", StringComparison.Ordinal)
            ? $"<TextBlock Text=\"{{Binding I18n[{(defect == "xaml" ? "typo" : "save-typo")}]}}\"/>" : "<TextBlock Text=\"{Binding I18n[save]}\"/>");
        var result = await RunGenerator(resources, output);
        Assert.NotEqual(0, result.ExitCode);
        var expected = defect switch
        {
            "missing" or "extra" => "Resource key set mismatch",
            "empty" => "Empty resource",
            "duplicate" => "Duplicate resource key",
            "format" => "Placeholder mismatch",
            "malformed-format" => "Invalid resource format",
            _ => "Unknown localization key"
        };
        Assert.Contains(expected, result.Output, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(output, "Constants", "LocalizationKeys.cs")), result.Output);
    }

    [Theory]
    [InlineData("Literal {{0}} and {0:N2}")]
    [InlineData("{{{0:N2}}}")]
    public async Task Generate_EscapedBracesAndNumericFormats_ValidatesWithoutTypedValues(string template)
    {
        using var directory = TestDirectory.Create();
        var resources = directory.Sub("Resources");
        Directory.CreateDirectory(resources);
        foreach (var suffix in new[] { "", ".ja", ".zh-Hans", ".zh-Hant" })
            new XDocument(new XElement("root", Entry("save", template)))
                .Save(Path.Combine(resources, $"LauncherStrings{suffix}.resx"));
        var output = directory.Sub("UI");
        Directory.CreateDirectory(Path.Combine(output, "Constants"));
        Directory.CreateDirectory(Path.Combine(output, "Resources"));
        var result = await RunGenerator(resources, output);
        Assert.True(result.ExitCode == 0, result.Output);
    }

    [Fact]
    public async Task Generate_CommittedCatalog_ChecksWithoutChangingFiles()
    {
        var result = await RunGenerator(TestRepository.ResourcesPath, TestRepository.PresentationPath, check: true);
        Assert.True(result.ExitCode == 0, result.Output);
    }

    [Fact]
    public async Task Check_GeneratedFileWasChanged_RejectsWithoutRewritingIt()
    {
        using var directory = TestDirectory.Create();
        var output = directory.Sub("UI");
        Directory.CreateDirectory(Path.Combine(output, "Constants"));
        Directory.CreateDirectory(Path.Combine(output, "Resources"));
        var generated = await RunGenerator(TestRepository.ResourcesPath, output);
        Assert.True(generated.ExitCode == 0, generated.Output);
        var path = Path.Combine(output, "Constants", "LocalizationKeys.cs");
        File.WriteAllText(path, "stale catalog");
        var check = await RunGenerator(TestRepository.ResourcesPath, output, check: true);
        Assert.NotEqual(0, check.ExitCode);
        Assert.Equal("stale catalog", File.ReadAllText(path));
    }

    [Fact]
    public async Task LocalizationContract_SingleSourceFilePassesButAnAdditionalEmptyDirectoryFails()
    {
        using var directory = TestDirectory.Create();
        var source = Directory.CreateDirectory(directory.Sub("Source")).FullName;
        var empty = Directory.CreateDirectory(directory.Sub("EmptySource")).FullName;
        File.WriteAllText(Path.Combine(source, "Example.cs"), "class Example { }");

        // Pass the directories as a PowerShell array, including when there is only one.
        var probe = directory.Sub("Check.ps1");
        File.WriteAllText(probe, "param($contract)\n& $contract -SourceDirectories $args");
        var contract = TestRepository.FromRepositoryRoot("scripts/Test-LocalizationContract.ps1");
        var valid = await RunScript(probe, contract, source);
        Assert.True(valid.ExitCode == 0, valid.Output);

        var invalid = await RunScript(probe, contract, source, empty);
        Assert.NotEqual(0, invalid.ExitCode);
        Assert.Contains("EmptySource", invalid.Output, StringComparison.Ordinal);
    }

    private static XElement Entry(string key, string value) => new("data", new XAttribute("name", key), new XElement("value", value));

    private static Task<(int ExitCode, string Output)> RunGenerator(string resources, string output, bool check = false)
    {
        var generator = TestRepository.FromRepositoryRoot("scripts/Generate-LocalizationCatalog.ps1");
        string[] arguments = ["-ResourcesDirectory", resources, "-OutputDirectory", output];
        return RunScript(generator, check ? [.. arguments, "-Check"] : arguments);
    }

    private static async Task<(int ExitCode, string Output)> RunScript(string script, params string[] arguments)
    {
        var start = new ProcessStartInfo("pwsh")
        {
            ArgumentList = { "-NoProfile", "-File", script },
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdout + await stderr);
    }
}
