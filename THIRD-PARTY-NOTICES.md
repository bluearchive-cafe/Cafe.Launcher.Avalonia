# Third-Party Notices

This file lists the NuGet packages distributed with Cafe Launcher and their licenses.
Regenerate with `scripts/New-ThirdPartyNotices.ps1` after changing dependencies.

Cafe Launcher itself is licensed under the MIT License; see `LICENSE`.

## Production projects scanned

The table below is the union of the resolved dependency graphs of every production
project, so a package referenced by only one of them is still disclosed:

- `Cafe.Launcher`
- `Cafe.Launcher.Core`
- `Cafe.Launcher.UI`
- `Cafe.Launcher.Updater`
- `Cafe.Launcher.Updater.Core`

## Self-contained .NET runtime

Release archives are self-contained: besides the packages below they redistribute the .NET
runtime and apphost bundled with the publishing SDK — `Microsoft.NETCore.App` from pinned .NET SDK `10.0.404`.
Both are MIT-licensed (https://github.com/dotnet/runtime/blob/main/LICENSE.TXT) and are not
resolved as NuGet packages, so they cannot appear in the table below: the table lists exactly
what `dotnet restore` resolves, and the RID-specific publish closure is outside its scope.
The archives carry this file and `LICENSE` next to the binaries.

| Package | Version | License | Required by | Source |
| --- | --- | --- | --- | --- |
| Avalonia | 12.2.2 | MIT ([text](https://licenses.nuget.org/MIT)) | UI, Cafe.Launcher | https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link |
| Avalonia.Angle.Windows.Natives | 2.1.27548.20260419 | LICENSE ([text](https://aka.ms/deprecateLicenseUrl)) | Cafe.Launcher | https://avaloniaui.net/ |
| Avalonia.BuildServices | 12.0.0 | MIT ([text](https://licenses.nuget.org/MIT)) | UI, Cafe.Launcher | https://avaloniaui.net/ |
| Avalonia.Controls.ColorPicker | 12.2.2 | MIT ([text](https://licenses.nuget.org/MIT)) | UI, Cafe.Launcher | https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link |
| Avalonia.Desktop | 12.2.2 | MIT ([text](https://licenses.nuget.org/MIT)) | Cafe.Launcher | https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link |
| Avalonia.FreeDesktop | 12.2.2 | MIT ([text](https://licenses.nuget.org/MIT)) | Cafe.Launcher | https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link |
| Avalonia.FreeDesktop.AtSpi | 12.2.2 | MIT ([text](https://licenses.nuget.org/MIT)) | Cafe.Launcher | https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link |
| Avalonia.HarfBuzz | 12.2.2 | MIT ([text](https://licenses.nuget.org/MIT)) | Cafe.Launcher | https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link |
| Avalonia.Native | 12.2.2 | MIT ([text](https://licenses.nuget.org/MIT)) | Cafe.Launcher | https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link |
| Avalonia.Remote.Protocol | 12.2.2 | MIT ([text](https://licenses.nuget.org/MIT)) | UI, Cafe.Launcher | https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link |
| Avalonia.Skia | 12.2.2 | MIT ([text](https://licenses.nuget.org/MIT)) | UI, Cafe.Launcher | https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link |
| Avalonia.Themes.Fluent | 12.2.2 | MIT ([text](https://licenses.nuget.org/MIT)) | Cafe.Launcher | https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link |
| Avalonia.Win32 | 12.2.2 | MIT ([text](https://licenses.nuget.org/MIT)) | Cafe.Launcher | https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link |
| Avalonia.X11 | 12.2.2 | MIT ([text](https://licenses.nuget.org/MIT)) | Cafe.Launcher | https://avaloniaui.net/?utm_source=nuget&utm_medium=referral&utm_content=project_homepage_link |
| AvaloniaUI.DiagnosticsSupport | 2.2.3 | see package | Cafe.Launcher | https://avaloniaui.net/ |
| CommunityToolkit.Mvvm | 8.4.2 | MIT ([text](https://licenses.nuget.org/MIT)) | UI, Cafe.Launcher | https://github.com/CommunityToolkit/dotnet |
| HarfBuzzSharp | 8.3.1.3 | MIT ([text](https://licenses.nuget.org/MIT)) | Cafe.Launcher | https://go.microsoft.com/fwlink/?linkid=868515 |
| HarfBuzzSharp.NativeAssets.Linux | 8.3.1.3 | MIT ([text](https://licenses.nuget.org/MIT)) | Cafe.Launcher | https://go.microsoft.com/fwlink/?linkid=868515 |
| HarfBuzzSharp.NativeAssets.macOS | 8.3.1.3 | MIT ([text](https://licenses.nuget.org/MIT)) | Cafe.Launcher | https://go.microsoft.com/fwlink/?linkid=868515 |
| HarfBuzzSharp.NativeAssets.WebAssembly | 8.3.1.3 | MIT ([text](https://licenses.nuget.org/MIT)) | Cafe.Launcher | https://go.microsoft.com/fwlink/?linkid=868515 |
| HarfBuzzSharp.NativeAssets.Win32 | 8.3.1.3 | MIT ([text](https://licenses.nuget.org/MIT)) | Cafe.Launcher | https://go.microsoft.com/fwlink/?linkid=868515 |
| Markdig | 1.8.0 | BSD-2-Clause ([text](https://licenses.nuget.org/BSD-2-Clause)) | UI, Cafe.Launcher | https://xoofx.github.io/markdig |
| MarkView.Avalonia | 12.5.1 | MIT ([text](https://licenses.nuget.org/MIT)) | UI, Cafe.Launcher | https://kryptos-fr.github.io/MarkView.Avalonia/ |
| Material.Icons | 3.0.2 | MIT ([text](https://licenses.nuget.org/MIT)) | UI, Cafe.Launcher | https://github.com/SKProCH/Material.Icons/ |
| Material.Icons.Avalonia | 3.0.2 | MIT ([text](https://licenses.nuget.org/MIT)) | UI, Cafe.Launcher | https://github.com/AvaloniaUtils/Material.Icons.Avalonia/ |
| MicroCom.Runtime | 0.11.7 | MIT ([text](https://licenses.nuget.org/MIT)) | UI, Cafe.Launcher | - |
| Microsoft.DotNet.ILCompiler | 10.0.15 | MIT ([text](https://licenses.nuget.org/MIT)) | Updater | https://dot.net/ |
| Microsoft.Extensions.DependencyInjection | 10.0.16 | MIT ([text](https://licenses.nuget.org/MIT)) | Core, UI, Cafe.Launcher | https://dot.net/ |
| Microsoft.Extensions.DependencyInjection.Abstractions | 10.0.16 | MIT ([text](https://licenses.nuget.org/MIT)) | Core, UI, Cafe.Launcher | https://dot.net/ |
| Microsoft.Extensions.Logging.Abstractions | 8.0.0 | MIT ([text](https://licenses.nuget.org/MIT)) | Cafe.Launcher | https://dot.net/ |
| Microsoft.IO.RecyclableMemoryStream | 3.0.1 | MIT ([text](https://licenses.nuget.org/MIT)) | Cafe.Launcher | https://github.com/Microsoft/Microsoft.IO.RecyclableMemoryStream |
| Microsoft.NET.ILLink.Tasks | 10.0.15 | MIT ([text](https://licenses.nuget.org/MIT)) | Updater | https://dot.net/ |
| runtime.win-x64.Microsoft.DotNet.ILCompiler | 10.0.15 | MIT ([text](https://licenses.nuget.org/MIT)) | Updater | https://dot.net/ |
| Serilog | 4.4.2 | Apache-2.0 ([text](https://licenses.nuget.org/Apache-2.0)) | Core, UI, Cafe.Launcher | https://serilog.net/ |
| Serilog.Sinks.Async | 2.2.0 | Apache-2.0 ([text](https://licenses.nuget.org/Apache-2.0)) | Core, UI, Cafe.Launcher | https://github.com/serilog/serilog/tree/main/src/Serilog.Sinks.Async |
| Serilog.Sinks.File | 8.0.0 | Apache-2.0 ([text](https://licenses.nuget.org/Apache-2.0)) | Core, UI, Cafe.Launcher | https://github.com/serilog/serilog/tree/main/src/Serilog.Sinks.File |
| Shirasagi0012.MaterialColorUtilities | 0.2.0 | Apache-2.0 ([text](https://licenses.nuget.org/Apache-2.0)) | UI, Cafe.Launcher | https://github.com/Shirasagi0012/MaterialColorUtilities |
| SkiaSharp | 3.119.4 | MIT ([text](https://licenses.nuget.org/MIT)) | UI, Cafe.Launcher | https://go.microsoft.com/fwlink/?linkid=868515 |
| SkiaSharp.NativeAssets.Linux | 3.119.4 | MIT ([text](https://licenses.nuget.org/MIT)) | UI, Cafe.Launcher | https://go.microsoft.com/fwlink/?linkid=868515 |
| SkiaSharp.NativeAssets.macOS | 3.119.4 | MIT ([text](https://licenses.nuget.org/MIT)) | UI, Cafe.Launcher | https://go.microsoft.com/fwlink/?linkid=868515 |
| SkiaSharp.NativeAssets.WebAssembly | 3.119.4 | MIT ([text](https://licenses.nuget.org/MIT)) | UI, Cafe.Launcher | https://go.microsoft.com/fwlink/?linkid=868515 |
| SkiaSharp.NativeAssets.Win32 | 3.119.4 | MIT ([text](https://licenses.nuget.org/MIT)) | UI, Cafe.Launcher | https://go.microsoft.com/fwlink/?linkid=868515 |
| Tmds.DBus.Protocol | 0.94.1 | MIT ([text](https://licenses.nuget.org/MIT)) | Cafe.Launcher | - |

## Windows video background runtime

Windows x64 builds also redistribute the pinned LGPL libmpv binary from
[zhongfly/mpv-winbuild](https://github.com/zhongfly/mpv-winbuild/releases/tag/2026-12-08-afd386480c).
This asset is restored separately from NuGet. Its manifest, source links, notices and
LGPL/GPL license texts travel in the `libmpv` directory; see `libmpv/NOTICE.md`.
