using System.Diagnostics;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Tests;

public sealed class WindowsProcessImageProbeTests
{
    [Fact]
    public void CreateProber_OnWindows_FindsTheCurrentProcessImage()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The image query uses Win32.");
        using var current = Process.GetCurrentProcess();

        var probe = WindowsProcessImageProbe.CreateProber()(current);

        Assert.Equal(ProcessImagePathProbeStatus.Found, probe.Status);
        Assert.Equal(Environment.ProcessPath, probe.ImagePath, ignoreCase: true);
    }

    [Fact]
    public void TryMapNtDevicePath_WhenPathsUseVolumeUncOrDosPrefixes_PreservesVolumeBoundaries()
    {
        var mappings = new (string Drive, string DevicePrefix)[]
        {
            ("C:", @"\Device\HarddiskVolume3"),
            ("D:", @"\Device\HarddiskVolume30")
        };

        Assert.Equal(
            @"C:\Steam\BlueArchive\BlueArchive.exe",
            WindowsProcessImageProbe.TryMapNtDevicePath(@"\Device\HarddiskVolume3\Steam\BlueArchive\BlueArchive.exe", mappings));
        Assert.Equal(
            @"D:\Games\BlueArchive_JP\BlueArchive.exe",
            WindowsProcessImageProbe.TryMapNtDevicePath(@"\Device\HarddiskVolume30\Games\BlueArchive_JP\BlueArchive.exe", mappings));
        Assert.Equal(
            @"\\server\share\BlueArchive.exe",
            WindowsProcessImageProbe.TryMapNtDevicePath(@"\Device\Mup\server\share\BlueArchive.exe", mappings));
        Assert.Equal(
            @"E:\Games\BlueArchive.exe",
            WindowsProcessImageProbe.TryMapNtDevicePath(@"\??\E:\Games\BlueArchive.exe", mappings));
        Assert.Null(WindowsProcessImageProbe.TryMapNtDevicePath(@"\Device\HarddiskVolume99\BlueArchive.exe", mappings));
    }

    [Fact]
    public void TryMapNtDevicePath_WhenInputsOrMappingsAreBlank_IgnoresThemAndMapsExactDevicePrefix()
    {
        var mappings = new (string Drive, string DevicePrefix)[]
        {
            ("", @"\Device\HarddiskVolume1"),
            ("B:", "   "),
            ("C:", @"\Device\HarddiskVolume3")
        };

        Assert.Null(WindowsProcessImageProbe.TryMapNtDevicePath(null, mappings));
        Assert.Null(WindowsProcessImageProbe.TryMapNtDevicePath("   ", mappings));
        Assert.Equal("C:", WindowsProcessImageProbe.TryMapNtDevicePath(@"\Device\HarddiskVolume3", mappings));
    }
}
