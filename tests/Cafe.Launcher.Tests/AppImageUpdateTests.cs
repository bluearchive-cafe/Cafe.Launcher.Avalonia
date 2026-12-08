using System.Security.Cryptography;
using System.Threading;
using Cafe.Launcher.Testing;
using Cafe.Launcher.Updater.Core;

namespace Cafe.Launcher.Tests;

public sealed class AppImageUpdateTests
{
    [Theory]
    [InlineData("true", true, true, UpdaterExitCode.Success)]
    [InlineData("false", true, true, UpdaterExitCode.PreviousVersionRestored)]
    [InlineData("true", true, false, UpdaterExitCode.PackageIntegrityFailure)]
    [InlineData("true", false, true, UpdaterExitCode.PackageLayoutInvalid)]
    public async Task ApplyAsync_ReplacesOnlyVerifiedImagesAndRestoresOnStartupFailure(
        string program, bool appImageHeader, bool validHash, UpdaterExitCode expected)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Uses the Linux ELF loader and coreutils.");
        using var root = TestDirectory.Create();
        var install = root.Sub("image directory");
        Directory.CreateDirectory(install);
        const string imageName = "Cafe Launcher renamed.AppImage";
        var destination = Path.Combine(install, imageName);
        var sibling = Path.Combine(install, "keep.txt");
        File.WriteAllText(sibling, "not part of the update");
        var previous = ReadImage("true").Concat(new byte[] { 0 }).ToArray();
        File.WriteAllBytes(destination, previous);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(destination, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var candidate = ReadImage(program, appImageHeader);
        var package = root.Sub("download.AppImage");
        File.WriteAllBytes(package, candidate);
        var arguments = new UpdaterArguments(UpdateApplyMode.AppImage, package, install, imageName,
            int.MaxValue, validHash ? Convert.ToHexString(SHA256.HashData(candidate)) : new string('0', 64),
            root.Sub("update-apply.log"));

        var result = await UpdateApplier.ApplyAsync(arguments, CancellationToken.None);

        Assert.Equal(expected, result);
        Assert.Equal(expected == UpdaterExitCode.Success ? candidate : previous, File.ReadAllBytes(destination));
        Assert.Equal("not part of the update", File.ReadAllText(sibling));
        Assert.Empty(Directory.EnumerateDirectories(install));
    }

    [Theory]
    [InlineData("success", UpdaterExitCode.Success)]
    [InlineData("start failure", UpdaterExitCode.PreviousVersionRestored)]
    [InlineData("blocked rollback", UpdaterExitCode.InstallMoveFailure)]
    [InlineData("missing download", UpdaterExitCode.InstallMoveFailure)]
    [InlineData("missing installed image", UpdaterExitCode.PackageLayoutInvalid)]
    [InlineData("unverified download", UpdaterExitCode.PackageIntegrityFailure)]
    [InlineData("wrong header", UpdaterExitCode.PackageLayoutInvalid)]
    [InlineData("relative directory", UpdaterExitCode.Usage)]
    [InlineData("nested filename", UpdaterExitCode.Usage)]
    [InlineData("parent filename", UpdaterExitCode.Usage)]
    public async Task ApplyAsync_ProtectsTheExistingPathAndProvidesRecovery(string scenario, UpdaterExitCode expected)
    {
        using var root = TestDirectory.Create();
        var previous = "\u007fELF\0\0\0\0AI\u0002old"u8.ToArray();
        var candidate = scenario == "wrong header"
            ? "\u007fELF\0\0\0\0not an image"u8.ToArray()
            : "\u007fELF\0\0\0\0AI\u0002new"u8.ToArray();
        const string name = "Custom Launcher.AppImage";
        var destination = root.Sub(name);
        var package = root.Sub("download.AppImage");
        if (scenario != "missing installed image")
        {
            File.WriteAllBytes(destination, previous);
        }

        if (scenario != "missing download")
        {
            File.WriteAllBytes(package, candidate);
        }

        var arguments = new UpdaterArguments(UpdateApplyMode.AppImage, package,
            scenario == "relative directory" ? "relative" : root.Path,
            scenario switch { "nested filename" => "outside/launcher", "parent filename" => "..", _ => name },
            int.MaxValue, Convert.ToHexString(SHA256.HashData(scenario == "unverified download" ? previous : candidate)),
            root.Sub("apply.log"));
        var launches = new List<byte[]>();

        var result = await AppImageUpdate.ApplyAsync(arguments, CancellationToken.None, info =>
        {
            Assert.Equal(destination, info.FileName);
            Assert.Equal(root.Path, info.WorkingDirectory);
            Assert.False(info.UseShellExecute);
            Assert.DoesNotContain("APPIMAGE", info.Environment.Keys);
            Assert.DoesNotContain("APPDIR", info.Environment.Keys);
            launches.Add(File.ReadAllBytes(info.FileName));
            if (launches.Count == 1 && scenario == "start failure")
            {
                throw new System.ComponentModel.Win32Exception("Could not start candidate");
            }

            if (scenario == "blocked rollback")
            {
                File.Delete(destination);
                Directory.CreateDirectory(destination);
                return Task.FromResult(false);
            }

            return Task.FromResult(true);
        });

        Assert.Equal(expected, result);
        switch (scenario)
        {
            case "success":
                Assert.Equal(candidate, Assert.Single(launches));
                Assert.Equal(candidate, File.ReadAllBytes(destination));
                break;
            case "start failure":
                Assert.Collection(launches, bytes => Assert.Equal(candidate, bytes), bytes => Assert.Equal(previous, bytes));
                Assert.Equal(previous, File.ReadAllBytes(destination));
                break;
            case "blocked rollback":
                Assert.Equal(candidate, Assert.Single(launches));
                var backup = Assert.Single(Directory.EnumerateFiles(root.Path, "previous.AppImage", SearchOption.AllDirectories));
                Assert.Equal(previous, File.ReadAllBytes(backup));
                Assert.Contains(backup, File.ReadAllText(arguments.LogPath));
                return;
            case "missing installed image":
                Assert.Empty(launches);
                Assert.False(File.Exists(destination));
                break;
            default:
                Assert.Empty(launches);
                Assert.Equal(previous, File.ReadAllBytes(destination));
                break;
        }

        Assert.Empty(Directory.EnumerateDirectories(root.Path));
    }

    private static byte[] ReadImage(string program, bool appImageHeader = true)
    {
        // The AppImage signature lives in ELF padding. Use actual executables to exercise
        // chmod and direct process startup, without requiring FUSE or a GUI in the unit suite.
        var bytes = File.ReadAllBytes(Path.Combine("/bin", program));
        if (appImageHeader)
        {
            "AI\u0002"u8.CopyTo(bytes.AsSpan(8));
        }

        return bytes;
    }
}
