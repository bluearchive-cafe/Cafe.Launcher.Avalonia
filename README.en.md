# Cafe Launcher

[简体中文](README.md) | [English](README.en.md)

An open-source, community-maintained desktop launcher for Blue Archive (JP), built with .NET 10 and Avalonia 12. Adopt an existing game directory from the official launcher or install from scratch, then update, repair, launch, manage Chinese-localized resources, and customize the appearance from one window.

[![Stars](https://img.shields.io/github/stars/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&label=Stars)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia)
[![Stable](https://img.shields.io/github/v/release/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&color=3fb950&label=Stable)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/latest)
[![Prerelease](https://img.shields.io/github/v/release/bluearchive-cafe/Cafe.Launcher.Avalonia?include_prereleases&style=flat-square&label=Prerelease)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases)
[![Downloads](https://img.shields.io/github/downloads/bluearchive-cafe/Cafe.Launcher.Avalonia/total?style=flat-square&label=Downloads&logo=github)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases)<br/>
[![Build](https://img.shields.io/github/actions/workflow/status/bluearchive-cafe/Cafe.Launcher.Avalonia/build.yml?style=flat-square&label=Build)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/actions/workflows/build.yml)
![.NET](https://img.shields.io/badge/.NET-10-512bd4?style=flat-square)
[![License](https://img.shields.io/github/license/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square)](LICENSE)
[![Platforms](https://img.shields.io/badge/platform-Windows%20%7C%20Linux-2E7DF6?style=flat-square)](#platforms)

[Download](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases) | [Documentation](https://docs.bluearchive.cafe/en/cafe-launcher/) | [FAQ](https://docs.bluearchive.cafe/en/cafe-launcher/faq) | [Report a problem](https://docs.bluearchive.cafe/en/cafe-launcher/feedback)

> [!IMPORTANT]
> This community project is not affiliated with Nexon, Nexon Games, Yostar, or the official Blue Archive team. Read the [User Agreement](TERMS.md) and [Privacy Policy](PRIVACY.md) before use; the Chinese versions of both documents are authoritative.

![Cafe Launcher key visual](docs/assets/key-visual.png)

## Highlights

- **Compatible with the official directory**: Reuses the official launcher's `manifest.json` and `game-launcher-config.json` for fresh installs, incremental updates, CRC64 integrity repair, launching/terminating the game, and uninstalling—switching launchers never requires re-downloading the game.
- **Dual download sources & transfer controls**: Choose between the Official download source and the Cafe download source, with up to 10 concurrent connections, pause/resume, resumable downloads, speed limits, and three launch verification modes (local manifest, remote manifest, or none).
- **Chinese-localized resource management**: Enter an 8-uppercase-letter localization UID in the Resource Panel to toggle game text, main story Chinese voice, and image/video packs.
- **Material 3 UI & four languages**: Ships in Simplified Chinese, Traditional Chinese, English, and Japanese, with theme modes, image/folder/video backgrounds, and wallpaper-derived dynamic color—previewed live before saving or discarding.
- **Play-time report & task automation**: Enable **Launch game on success** during install, update, or repair. Hover the clock icon next to **Start Game** for today's play time, or click it to open the standalone Game Report (lifetime total, 24h / 7d / 30d bar charts, hourly/daily breakdown, and the last 10 task records).
- **Local-first & verified self-updates**: Settings, download recovery state, and diagnostic logs remain on your machine and are never uploaded automatically (only the Resource Panel submits your localization UID and resource toggles to the BlueArchive.Cafe service). The launcher never modifies or injects code into the game process. Windows and Linux x64 (AppImage, DEB, RPM, Arch) support `SHA256SUMS`-verified in-app updates.

## Platforms

| Platform | Packages | Support status |
| --- | --- | --- |
| Windows 10 1809+ / 11 (x64) | Installer (`setup.exe`), portable `.zip` | **Supported**. Published as Native AOT (no separate .NET needed), with full game launch, video backgrounds, and in-app updates |
| Linux (x64) | DEB, RPM, Arch, AppImage, tar.gz | **Experimental**. Launches via user-provided UMU / Proton or Wine; AppImage, DEB, RPM, and Arch support in-app updates |

> Use the latest stable release for everyday play; prereleases are for testing. On Linux `tar.gz`, update manually from the Releases page.

## Quick start

1. Download the latest stable package for your platform from [Releases](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases). Most Windows users should choose `Cafe.Launcher_v<version>_setup.exe`; extract the entire portable ZIP before running `Cafe.Launcher.exe`.
2. Complete the first-run setup wizard (language, legal agreements, game directory, download source, and proxy):
   - **Adopt an existing install**: Select your existing `BlueArchive_JP` folder.
   - **Fresh install**: Choose a base directory and confirm the final `YostarGames/BlueArchive_JP` path.
3. Click **Start Game** when ready (switches to **Terminate Game** while starting or running). Update checks, repair, opening the game folder, and uninstall are in the menu beside the primary button.

Handy shortcuts:
- **Play-time tracking**: Toggle play-time and task recording in **Settings → Game**; click the clock icon beside **Start Game** for the Game Report (legacy entries without timestamps count toward the lifetime total only).
- **Connection checks & preferences backup**: Test download-source connectivity under **Settings → Download & Network**; import or export `Cafe.preferences.json` by folder under **Settings → Advanced**.
- **Wallpaper cycling**: When using a wallpaper folder, right-click the title bar to advance to the next image.

Full user guides: [Installation & first run](https://docs.bluearchive.cafe/en/cafe-launcher/installation) | [Game operations](https://docs.bluearchive.cafe/en/cafe-launcher/operations) | [Settings reference](https://docs.bluearchive.cafe/en/cafe-launcher/settings) | [Resource Panel](https://docs.bluearchive.cafe/en/cafe-launcher/resource-panel) | [Uninstall & data](https://docs.bluearchive.cafe/en/cafe-launcher/uninstall)

### Windows security warnings

Windows packages are not currently Authenticode-signed and may trigger Microsoft Defender SmartScreen ("unknown publisher") or Windows 11 Smart App Control. These prompts come from signing and reputation policies and do not indicate malware:

- Download only from official [Releases](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases) and verify packages against the release's `SHA256SUMS`.
- On SmartScreen, select **More info** → **Run anyway**. For the portable ZIP, open **Properties** and check **Unblock** before extracting.
- Smart App Control typically offers no override; disabling it reduces system protection and turning it back on usually requires resetting Windows. Bypassing prompts is your own decision; maintainers do not recommend disabling OS security globally.

See [Installation: Windows security warnings](https://docs.bluearchive.cafe/en/cafe-launcher/installation#windows-security-warnings) for details.

## More details

<details>
<summary>Linux compatibility runtime</summary>

Anti-cheat compatibility on Linux depends on your distro, runner, Proton build, and GPU drivers. Historical hardware testing covers Arch Linux + UMU 1.4.4 + UMU-Proton 10.0-4 on NTFS3, which cannot guarantee other setups or future game updates. See [Compatibility runtime](https://docs.bluearchive.cafe/en/cafe-launcher/settings#compatibility-runtime-linux-only) for setup, optional MangoHud overlay, and troubleshooting.

</details>

<details>
<summary>Wallpaper credits, video backgrounds, and appearance</summary>

- **Bundled default wallpaper**: [《初めてのゲーム》](https://www.pixiv.net/artworks/142932674) by [めるき (Meruki)](https://www.pixiv.net/users/15737611). Copyright remains with the artist and is excluded from this project's MIT license.
- **December 8 Easter egg wallpaper**: Midori & Momoi [birthday illustration](https://www.bilibili.com/opus/1279448041433071621) by Bilibili creator 与星bot, used with permission. Copyright remains with the artist and is excluded from this project's MIT license.
- **Remote & custom media**: Remote backgrounds are fetched on demand from the official configuration and cached locally (never bundled in releases). Custom images, videos, and folders stay strictly local.
- **Video backgrounds**: Windows x64 and Linux portable builds bundle libmpv; Linux system packages declare it via the package manager. Volume defaults to 0 (with an independent mute switch preserving your volume). Playback pauses when minimized, hidden to tray, or unfocused; reduced motion pauses on the first frame. Accent colors are sampled from the cover or first frame. See [Background](https://docs.bluearchive.cafe/en/cafe-launcher/settings#background).

</details>

<details>
<summary>User data directories and uninstall scope</summary>

Launcher binaries, user data, and the game directory are separate: uninstalling the launcher preserves the game; uninstalling the game inside the app deletes the entire game directory by default (including files outside the manifest), so review the confirmed scope carefully.

| Platform | User data directory |
| --- | --- |
| Windows | `%LOCALAPPDATA%\Cafe Launcher` |
| Linux | `$XDG_DATA_HOME/cafe-launcher` (`~/.local/share/cafe-launcher` if XDG path is unset or relative) |

Linux upgrades automatically attempt to migrate the legacy `Cafe Launcher` folder in the same data home while preserving existing files. Verify your active path via **Settings → Advanced → Open Data Directory** before manual cleanup.

</details>

<details>
<summary>Sharing a game directory with the official launcher</summary>

If you switch launchers and change the download source, run **Repair** as prompted so local files match the selected manifest; avoid running both launchers against the same directory simultaneously.

</details>

## Development

Install the .NET 10 SDK pinned in [global.json](global.json) and PowerShell 7, then run from the repository root:

```powershell
pwsh ./build.ps1
dotnet run --project ./src/Cafe.Launcher/Cafe.Launcher.csproj
```

- `build.ps1` builds the launcher host graph by default; pass `-IncludeUpdater` to include the standalone updater, or run `pwsh ./dev.ps1 updater` to build it and run updater unit tests.
- Debug builds use an isolated single-instance suffix so they never activate an installed production launcher; VS Code and Visual Studio / Rider launch profiles preset isolated dev-instance variables.
- See the [Development guide](docs/DEVELOPMENT.md) (Chinese) for full environment setup, data isolation, testing, packaging, and release workflows.

<details>
<summary>Repository documentation and related projects</summary>

| Need | Entry point |
| --- | --- |
| Browse all docs by role or task | [Documentation map](docs/README.md) |
| Setup, commands, validation, dependencies, release | [Development guide](docs/DEVELOPMENT.md) |
| Assembly boundaries, coding, localization, DI, tests | [Implementation conventions](PROJECT_CONVENTIONS.md) |
| Behavior contracts & four-language terminology | [Domain contracts](CONTEXT.md), [terminology](UBIQUITOUS_LANGUAGE.md) |
| Architecture decisions & current audit ledger | [ADRs](docs/design/adr/README.md), [audit ledger](CODEBASE_AUDIT.md) |
| Task router for coding agents | [AGENTS.md](AGENTS.md) |
| Release metadata proxy, notices, and download mirrors | [Cafe.Launcher.Backend](https://github.com/bluearchive-cafe/Cafe.Launcher.Backend), [Cafe.Launcher.Downloads](https://github.com/bluearchive-cafe/Cafe.Launcher.Downloads) |

</details>

## License and acknowledgments

Source code is licensed under the [MIT License](LICENSE); third-party notices are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Thanks to Avalonia, CommunityToolkit.Mvvm, Material.Icons.Avalonia, and everyone who tested, translated, or reported issues.
