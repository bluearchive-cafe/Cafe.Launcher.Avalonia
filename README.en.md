# Cafe Launcher

[Simplified Chinese](README.md) | [English](README.en.md)

A community-built desktop launcher for Blue Archive JP, built with .NET 10 and Avalonia. Adopt an existing game directory from the official launcher or install from scratch, then update, repair, launch, manage Chinese-localized resources, and customize the interface from one window.

[![Stars](https://img.shields.io/github/stars/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&label=Stars)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia)
[![Stable](https://img.shields.io/github/v/release/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&color=3fb950&label=Stable)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/latest)
[![Prerelease](https://img.shields.io/github/v/release/bluearchive-cafe/Cafe.Launcher.Avalonia?include_prereleases&style=flat-square&label=Prerelease)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases)
[![Downloads](https://img.shields.io/github/downloads/bluearchive-cafe/Cafe.Launcher.Avalonia/total?style=flat-square&label=Downloads&logo=github)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases)<br/>
[![Build](https://img.shields.io/github/actions/workflow/status/bluearchive-cafe/Cafe.Launcher.Avalonia/build.yml?style=flat-square&label=Build)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/actions/workflows/build.yml)
![.NET](https://img.shields.io/badge/.NET-10-512bd4?style=flat-square)
[![License](https://img.shields.io/github/license/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square)](LICENSE)
[![Platforms](https://img.shields.io/badge/platform-Windows%20%7C%20macOS%20%7C%20Linux-2E7DF6?style=flat-square)](#platforms)

[Download](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases) | [Documentation](https://docs.bluearchive.cafe/en/cafe-launcher/) | [FAQ](https://docs.bluearchive.cafe/en/cafe-launcher/faq) | [Report a problem](https://docs.bluearchive.cafe/en/cafe-launcher/feedback)

> [!IMPORTANT]
> This community project is not affiliated with Nexon, Nexon Games, Yostar, or the official Blue Archive team. Read the [User Agreement](TERMS.md) and [Privacy Policy](PRIVACY.md) before use; the Chinese versions of both documents are authoritative.

![Cafe Launcher key visual](docs/assets/key-visual.png)

## Highlights

- **Compatible with the official directory**: Reuses the official launcher's `manifest.json` and `game-launcher-config.json` for installing, incremental updates, CRC64 repair, launching, terminating the game, and uninstalling without re-downloading the whole game.
- **Dual download sources and transfer controls**: Supports both the Official download source and the Cafe download source, with up to 10 concurrent transfers, pause and resume, resumable downloads, speed limits, and three launch verification modes (local manifest, remote manifest, or none).
- **Chinese-localized resources**: Enter an eight-uppercase-letter localization UID in the Resource Panel to toggle game text, main story Chinese voice, and images and videos.
- **Customizable appearance**: Available in English, Simplified Chinese, Traditional Chinese, and Japanese, with themes, image and video backgrounds, wallpaper-derived colors, and live preview before saving or discarding.
- **Local-first and verified updates**: Settings, download recovery records, and diagnostic logs stay on your device and are never uploaded automatically (only the Resource Panel submits the localization UID and resource switches to the BlueArchive.Cafe service). The launcher does not modify or inject code into the game process. Windows and Linux x64 (AppImage, DEB, RPM, Arch) support `SHA256SUMS`-verified in-app updates.

## Platforms

| Platform | Packages | Scope |
| --- | --- | --- |
| Windows 10 1809+ / 11 (x64) | Installer, portable ZIP | **Supported**. Published as Native AOT (no separate .NET needed), including game launch, video backgrounds, and in-app updates |
| Linux (x64) | DEB, RPM, Arch, AppImage, tar.gz | **Experimental**. Launches via separately installed UMU / Proton or Wine; AppImage, DEB, RPM, and Arch support in-app updates |
| macOS (Apple Silicon) | `.app` ZIP | **Experimental**. Installs, updates, and repairs game files with video backgrounds; cannot launch the game |

> Choose the latest stable release for everyday use; prereleases are testing builds. On macOS and Linux `tar.gz`, update manually from the release page.

## Quick start

1. Download the latest stable package for your platform from [Releases](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases) (most Windows users should use `Cafe.Launcher_v<version>_setup.exe`; extract the entire portable ZIP before running `Cafe.Launcher.exe`).
2. Complete the setup wizard for language, legal agreements, game path, download source, and proxy. Select an existing `BlueArchive_JP` directory to adopt it, or pick a base directory and confirm the final `YostarGames/BlueArchive_JP` path for a fresh install.
3. Select **Start Game** once ready (switches to **Terminate Game** while starting or running). Update checks, repair, opening the game directory, and uninstall live in the adjacent menu.

During installation, updates or repairs, select **Launch game on success** for that task. Hover the clock icon next to **Start Game** to see today's play time, or click it to open the standalone game report with total play time, charts and the last 10 task results. Choose 24 hours, 7 days or 30 days and expand **Time breakdown** to see hourly or daily durations. Older records without timestamps count toward the lifetime total only. Manage recording under **Settings → Game**. Run connection checks under **Download & Network**. In **Advanced**, select a folder to import or export `Cafe.preferences.json`. With a wallpaper folder selected, right-click the title bar to switch wallpapers.

Full guides: [Installation and first run](https://docs.bluearchive.cafe/en/cafe-launcher/installation) | [Game operations](https://docs.bluearchive.cafe/en/cafe-launcher/operations) | [Settings reference](https://docs.bluearchive.cafe/en/cafe-launcher/settings) | [Resource Panel](https://docs.bluearchive.cafe/en/cafe-launcher/resource-panel) | [Uninstall and data](https://docs.bluearchive.cafe/en/cafe-launcher/uninstall)

### Windows security warnings

Windows packages are currently not Authenticode-signed and may trigger Microsoft Defender SmartScreen ("unknown publisher") or Windows 11 Smart App Control. These prompts come from signing and reputation policies and do not indicate malware:

- Download only from [Releases](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases) and verify files against the same release's `SHA256SUMS`.
- On SmartScreen, expand **More info** and choose **Run anyway**. For the portable ZIP, open **Properties** and check **Unblock** before extracting.
- Smart App Control usually offers no override; turning it off reduces system protection and turning it back on normally requires resetting Windows. Bypassing prompts is your own decision, and the maintainers do not recommend disabling security features globally.

See [Windows security warnings](https://docs.bluearchive.cafe/en/cafe-launcher/installation#windows-security-warnings) for complete details.

## More details

<details>
<summary>Linux compatibility runtime</summary>

Linux anti-cheat compatibility depends on your distribution, runner, Proton build, and drivers. Historical hardware testing covers Arch Linux + UMU 1.4.4 + UMU-Proton 10.0-4 on NTFS3, which does not guarantee other setups or future game versions. See [Compatibility runtime](https://docs.bluearchive.cafe/en/cafe-launcher/settings#compatibility-runtime-linux-only) for configuration, the optional MangoHud overlay, and troubleshooting.

</details>

<details>
<summary>Wallpaper credits, video backgrounds, and appearance</summary>

- **Bundled default wallpaper**: [《初めてのゲーム》](https://www.pixiv.net/artworks/142932674) by [めるき (Meruki)](https://www.pixiv.net/users/15737611). Copyright remains with the artist and is not covered by this project's MIT license.
- **December 8 Easter egg wallpaper**: Midori & Momoi [birthday illustration](https://www.bilibili.com/opus/1279448041433071621) by Bilibili creator 与星bot, used with permission. Copyright remains with the artist and is not covered by this project's MIT license.
- **Remote and custom media**: Remote backgrounds are fetched on demand from the official launcher configuration and cached locally (never bundled in releases). Custom images, videos, or folders stay local and are never uploaded.
- **Video backgrounds**: Windows x64 and Linux/macOS portable builds bundle the video runtime; Linux system packages declare it via the package manager. Volume defaults to 0 (with an independent mute switch that retains your chosen volume). Playback pauses when minimized, hidden to tray, or when the window loses focus, and reduced motion pauses playback on the first frame. Accent colors are sampled from the cover or first frame. See [Background](https://docs.bluearchive.cafe/en/cafe-launcher/settings#background).

</details>

<details>
<summary>User data directories and uninstall scope</summary>

Launcher binaries, user data, and the game directory are independent. Uninstalling the launcher keeps the game; uninstalling the game inside the app deletes the entire game directory by default (including files outside the manifest), so review the confirmed scope first.

| Platform | User data directory |
| --- | --- |
| Windows | `%LOCALAPPDATA%\Cafe Launcher` |
| macOS | `~/Library/Application Support/Cafe Launcher` |
| Linux | `$XDG_DATA_HOME/cafe-launcher` (`~/.local/share/cafe-launcher` without a valid absolute XDG path) |

Linux upgrades automatically attempt to migrate the legacy `Cafe Launcher` folder in the same data home while keeping existing files. Verify the active path under **Settings → Advanced → Open Data Directory** before cleaning up.

</details>

<details>
<summary>Differences from the official launcher</summary>

After switching download sources, repair as prompted so game files match the selected manifest; avoid operating both launchers on the same directory at once. For a historical protocol and feature breakdown, see the [official launcher v1.7.2 comparison](docs/research/official-launcher-v1.7.2-comparison.md) (the current official build may differ).

</details>

## Development

Install the .NET SDK pinned in [global.json](global.json) and PowerShell 7, then run from the repository root:

```powershell
pwsh ./build.ps1
dotnet run --project ./src/Cafe.Launcher/Cafe.Launcher.csproj
```

`build.ps1` builds the launcher host graph by default; pass `-IncludeUpdater` to also build the standalone updater, or run `pwsh ./dev.ps1 updater` to build it and run update tests. Debug launches use a separate single-instance suffix so they do not activate an installed production launcher, and the checked-in VS Code and launchSettings profiles preset an isolated dev instance. See the [Development guide](docs/DEVELOPMENT.md) (Chinese) for environment setup, debug data isolation, testing, and verification.

<details>
<summary>Repository documentation and related projects</summary>

| Need | Entry point |
| --- | --- |
| Browse all docs by usage, development, design, or history | [Documentation map](docs/README.md) |
| Environment, commands, validation, dependencies, release | [Development guide](docs/DEVELOPMENT.md) |
| Assembly boundaries, coding, localization, DI, and tests | [Implementation conventions](PROJECT_CONVENTIONS.md) |
| Behavior contracts and four-language terminology | [Domain contracts](CONTEXT.md), [terminology](UBIQUITOUS_LANGUAGE.md) |
| Architecture decisions and audit ledger | [ADRs](docs/design/adr/README.md), [audit ledger](CODEBASE_AUDIT.md) |
| Task entry point for coding agents | [AGENTS.md](AGENTS.md) |
| Server release metadata, notices, and download mirrors | [Cafe.Launcher.Backend](https://github.com/bluearchive-cafe/Cafe.Launcher.Backend), [Cafe.Launcher.Downloads](https://github.com/bluearchive-cafe/Cafe.Launcher.Downloads) |

</details>

## License and acknowledgments

Source code is licensed under the [MIT License](LICENSE); third-party notices are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Thanks to Avalonia, CommunityToolkit.Mvvm, Material.Icons.Avalonia, and everyone who tested, translated, or reported issues.
