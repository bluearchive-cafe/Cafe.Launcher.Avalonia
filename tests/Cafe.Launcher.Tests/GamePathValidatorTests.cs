using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.Testing;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Tests;

public sealed class GamePathValidatorTests
{
    [Theory]
    [InlineData("data/file.bin")]
    [InlineData("subdir/nested/file.bin")]
    [InlineData("./data/file.bin")]
    public void GetSafePath_WhenPathIsSafe_ReturnsNormalizedPath(string relativePath)
    {
        var gamePath = Path.Combine(Path.GetTempPath(), "GameDir");

        var result = GamePathValidator.GetSafePath(gamePath, relativePath);

        Assert.StartsWith(Path.GetFullPath(gamePath) + Path.DirectorySeparatorChar, result);
    }

    [Theory]
    [InlineData("../outside.bin")]
    [InlineData("data/../../outside.bin")]
    [InlineData("..\\escape.bin")]
    public void GetSafePath_WhenPathEscapes_ThrowsInvalidOperation(string relativePath)
    {
        var gamePath = Path.Combine(Path.GetTempPath(), "GameDir");

        var ex = Assert.Throws<InvalidOperationException>(
            () => GamePathValidator.GetSafePath(gamePath, relativePath));
        Assert.Contains("escapes", ex.Message);
    }

    [Fact]
    public void GetSafePath_WhenPathIsEmpty_ReturnsGameRoot()
    {
        var gamePath = Path.Combine(Path.GetTempPath(), "GameDir");

        var result = GamePathValidator.GetSafePath(gamePath, "");

        Assert.Equal(Path.GetFullPath(gamePath), result);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("./")]
    [InlineData("sub/..")]
    [InlineData("sub\\..")]
    public void GetSafeFilePath_WhenPathDoesNotNameFile_ThrowsInvalidOperation(string relativePath)
    {
        var gamePath = Path.Combine(Path.GetTempPath(), "GameDir");

        var exception = Assert.Throws<InvalidOperationException>(
            () => GamePathValidator.GetSafeFilePath(gamePath, relativePath));

        Assert.Contains("does not name a file", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GetSafeFilePath_WhenPathNamesFile_ReturnsFullPath()
    {
        var gamePath = Path.Combine(Path.GetTempPath(), "GameDir");

        var result = GamePathValidator.GetSafeFilePath(gamePath, "data/file.bin");

        Assert.Equal(Path.GetFullPath(Path.Combine(gamePath, "data", "file.bin")), result);
    }

    [Fact]
    public void GetSafePath_WhenGameRootIsDriveRoot_DoesNotDuplicateSeparator()
    {
        var driveRoot = Path.GetPathRoot(Path.GetTempPath())!;

        // If the root is a drive root (e.g. "C:\"), a valid relative path should be safe.
        var result = GamePathValidator.GetSafePath(driveRoot, "test.bin");

        Assert.StartsWith(driveRoot.TrimEnd(Path.DirectorySeparatorChar), result);
    }

    [Fact]
    public void GetSafePath_WhenExistingDirectoryIsSymbolicLink_ThrowsInvalidOperation()
    {
        var tempDir = TestDirectory.Create();
        var gamePath = Path.Combine(tempDir, "GameDir");
        var outsidePath = Path.Combine(tempDir, "Outside");
        var linkPath = Path.Combine(gamePath, "linked");
        Directory.CreateDirectory(gamePath);
        Directory.CreateDirectory(outsidePath);

        try
        {
            TestSymlinks.CreateDirectorySymbolicLinkOrSkip(linkPath, outsidePath);

            var exception = Assert.Throws<InvalidOperationException>(
                () => GamePathValidator.GetSafePath(gamePath, "linked/file.bin"));

            Assert.Contains("reparse point", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(linkPath))
            {
                Directory.Delete(linkPath);
            }

            tempDir.Dispose();
        }
    }

    [Fact]
    public void GetSafePath_WhenGameRootIsSymbolicLink_ThrowsInvalidOperation()
    {
        var tempDir = TestDirectory.Create();
        var actualGamePath = Path.Combine(tempDir, "ActualGameDir");
        var linkedGamePath = Path.Combine(tempDir, "LinkedGameDir");
        Directory.CreateDirectory(actualGamePath);

        try
        {
            TestSymlinks.CreateDirectorySymbolicLinkOrSkip(linkedGamePath, actualGamePath);

            var exception = Assert.Throws<InvalidOperationException>(
                () => GamePathValidator.GetSafePath(linkedGamePath, "data/file.bin"));

            Assert.Contains("reparse point", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(linkedGamePath))
            {
                Directory.Delete(linkedGamePath);
            }

            tempDir.Dispose();
        }
    }

    [Fact]
    public void EnsureGameDirectoryName_WhenPathHasTrailingSeparator_AcceptsExpectedFolderName()
    {
        var gamePath = Path.Combine(Path.GetTempPath(), "YostarGames", "BlueArchive_JP") + Path.DirectorySeparatorChar;

        GamePathValidator.EnsureGameDirectoryName(gamePath, "BlueArchive_JP");
    }

    [Fact]
    public void GetSafePath_WhenExistingComponentIsDanglingSymbolicLink_ThrowsInvalidOperation()
    {
        var tempDir = TestDirectory.Create();
        var gamePath = Path.Combine(tempDir, "GameDir");
        var outsidePath = Path.Combine(tempDir, "Outside");
        var linkPath = Path.Combine(gamePath, "dangling");
        Directory.CreateDirectory(gamePath);
        Directory.CreateDirectory(outsidePath);

        try
        {
            TestSymlinks.CreateDirectorySymbolicLinkOrSkip(linkPath, outsidePath);
            Directory.Delete(outsidePath);

            var exception = Assert.Throws<InvalidOperationException>(
                () => GamePathValidator.GetSafePath(gamePath, "dangling/file.bin"));

            Assert.Contains("reparse point", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            try
            {
                Directory.Delete(linkPath);
            }
            catch (IOException)
            {
            }

            tempDir.Dispose();
        }
    }
}

public sealed class GamePathValidatorPlatformTests
{
    [Fact]
    public void PathComparison_IsCaseInsensitiveOnlyOnWindows()
    {
        var expected = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        Assert.Equal(expected, GamePathValidator.PathComparison);
    }
}
