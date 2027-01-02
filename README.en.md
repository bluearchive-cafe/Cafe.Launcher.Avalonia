<div align="center">

# Cafe Launcher

<img src="docs/assets/key-visual.png" alt="Cafe Launcher Key Visual" width="100%" />

[![Stars](https://img.shields.io/github/stars/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&label=Stars&color=efb700&logo=github)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia)
[![Downloads](https://img.shields.io/github/downloads/bluearchive-cafe/Cafe.Launcher.Avalonia/total?style=flat-square&label=Downloads&color=0969da&logo=github)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases)
[![Stable](https://img.shields.io/github/v/release/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&color=3fb950&label=Stable)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/latest)
[![Prerelease](https://img.shields.io/github/v/release/bluearchive-cafe/Cafe.Launcher.Avalonia?include_prereleases&style=flat-square&color=f0883e&label=Prerelease)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases)<br/>
[![Build](https://img.shields.io/github/actions/workflow/status/bluearchive-cafe/Cafe.Launcher.Avalonia/build.yml?style=flat-square&label=Build)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/actions/workflows/build.yml)
![Avalonia 12](https://img.shields.io/badge/Avalonia-12-8B5CF6?style=flat-square)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square)
[![License](https://img.shields.io/github/license/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&label=License&color=2ea043)](LICENSE)
[![Platforms](https://img.shields.io/badge/Platforms-Windows%20%7C%20Linux-2E7DF6?style=flat-square)](#downloads-and-user-guides)

**An open-source community desktop launcher for Blue Archive (JP)**

Built with .NET 10 and Avalonia 12, with a Material 3 interface.<br/>
Reuse an existing game directory from the official launcher or install from scratch; update, verify and repair, launch, manage Chinese-localized resources, and customize the appearance in a single window.

**[Download](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases)** | [User guides](https://docs.bluearchive.cafe/en/cafe-launcher/) | [FAQ](https://docs.bluearchive.cafe/en/cafe-launcher/faq) | [Report a problem](https://docs.bluearchive.cafe/en/cafe-launcher/feedback)

[简体中文](README.md) | **English**

</div>

> [!IMPORTANT]
> This community project is not affiliated with Nexon, Nexon Games, Yostar, or the official Blue Archive team. Read the [User Agreement](TERMS.md) and [Privacy Policy](PRIVACY.md) before use; the Chinese versions of both documents are authoritative.

> [!NOTE]
> The `main` branch has been re-initialized as a fresh starting point for v2.<br/>
> The complete v1 codebase and commit history from the Yostar era are archived in the [`legacy/v1`](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/tree/legacy/v1) branch.

---

## Key Features

- **Game management**: Reuse an existing game directory from the official launcher or install from scratch. Update incrementally, verify and repair files with CRC64, launch the game, and create shortcuts.
- **Move game folder**. In Game settings, select a destination parent folder, check the paths and free space, then choose “Copy and switch”. The launcher verifies manifest files, installation records and StreamingAssets. After saving and switching paths, it rechecks both copies and removes matching originals by default. Clear the checkbox to keep them. Files that could not be removed are listed. Unrelated files and the compatibility environment stay in place.
- **Downloads and network**: Choose between the Official and Cafe download sources; pause, resume, and limit transfer speed. Free space is checked before downloading, and both system proxies and direct connections are supported.
- **Chinese-localized resources**: With the Cafe download source selected, manage game text, main story voices, images, and videos in the Resource Panel, and link preferences through an eight-letter uppercase localization UID.
- **Appearance and language**: Supports Material 3 dynamic color, light and dark themes, and image or video backgrounds. The interface is available in Simplified Chinese, Traditional Chinese, English, and Japanese.
- **Play records and diagnostics**: Review play time and recent tasks locally. Crash reports and logs remain on your device; exporting and sharing them is always your choice.

## Downloads and User Guides

[Downloads](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases) | [User guides](https://docs.bluearchive.cafe/en/cafe-launcher/) | [Installation and first run](https://docs.bluearchive.cafe/en/cafe-launcher/installation) | [FAQ](https://docs.bluearchive.cafe/en/cafe-launcher/faq)

v2 targets Windows 10 version 1809 or later (x64) and Linux x64. The online guides focus on stable releases. Before trying v2, check the [prerelease notes](CHANGELOG_RELEASE.md) for changes to data locations and what to back up.

## Development and Contributions

[Engineering docs (Chinese)](docs/README.md) | [Contributing](CONTRIBUTING.md) | [Security policy](SECURITY.md) | [Terms of service](TERMS.md) | [Privacy policy](PRIVACY.md)

### Building from Source

Install the .NET SDK specified in [global.json](global.json) and PowerShell 7 (`pwsh`). Full verification also requires the [Native AOT toolchain](docs/dev/development.md#1-环境准备).

```powershell
# Build the launcher and updater, then run the launcher
pwsh ./build.ps1 -IncludeUpdater
dotnet run --project ./src/Cafe.Launcher/Cafe.Launcher.csproj --no-build

# Run unit tests and Avalonia headless UI tests
pwsh ./test.ps1

# Run full pre-submission verification (localization contract, coverage ratchet, Release build & updater smoke test)
pwsh ./verify.ps1
```

## Feedback & Community

- **Bug Reports & Feature Requests**: Submit via [GitHub Issues](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/issues) using the provided templates.
- **Questions & Discussions**: Join [GitHub Discussions](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/discussions).
- **Security Vulnerabilities**: Report privately by emailing [feedback@bluearchive.cafe](mailto:feedback@bluearchive.cafe) as described in [SECURITY.md](SECURITY.md).

## Acknowledgements

Thanks to all community contributors who participated in development, testing, and feedback during v1 (including MF-Dust, Steve16234, and everyone who submitted issues and suggestions).

The default wallpaper [初めてのゲーム](https://www.pixiv.net/artworks/142932674) is by めるき (Meruki). The [December 8 birthday illustration](https://www.bilibili.com/opus/1279448041433071621) is by 与星bot. Both works belong to their respective artists and are excluded from the project's software license.

## Disclaimer

Cafe Launcher is an unofficial, community-maintained desktop launcher with no affiliation with or endorsement from NEXON, NEXON Games, Yostar, or Blue Archive. It manages game installation and launching without modifying game memory, injecting code, or bypassing anti-cheat protections.

## License

- Cafe Launcher source code is licensed under the [MIT License](LICENSE). See the [Terms of Service](TERMS.md) for community service rules.
- Bundled third-party libraries and the native `libmpv` video runtime are governed by their respective licenses; see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and [native/libmpv/NOTICE.md](native/libmpv/NOTICE.md).
