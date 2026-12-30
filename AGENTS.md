# AGENTS.md

Repository operating reference for coding agents working in `Cafe.Launcher.Avalonia`.

## Architecture & Module Boundaries

Solution layout is defined in `Cafe.Launcher.slnx` (5 production projects, 2 test projects):

- `src/Cafe.Launcher` — `WinExe` host, `Program.cs` (single-instance lock/signals, `--launch-game`, `--crash-report`), and composition root (`Composition/ServiceConfiguration.cs`).
- `src/Cafe.Launcher.UI` — Avalonia presentation layer (`Features/`, `ViewModels/`, `Views/`, `Resources/*.resx`). Depends on `Core`; uses Material 3 (`Shirasagi0012.MaterialColorUtilities`) for the main app and isolated Fluent styling for the crash window.
- `src/Cafe.Launcher.Core` — Avalonia-free business core (data root, HTTP/download/CRC64, Linux Wine/Proton runtime, update trust validation, Serilog diagnostics). Depends only on `Updater.Core`.
- `src/Cafe.Launcher.Updater.Core` — Zero-NuGet, `InvariantGlobalization=true` update engine (`PackageIntegrity`, `UpdateApplier`). Keep it Native AOT and trim-safe.
- `src/Cafe.Launcher.Updater` — Standalone Native AOT helper executable (`win-x64` and `linux-x64` Release).

## Commands (Run via `pwsh`)

- Fast build: `pwsh ./build.ps1 -IncludeUpdater`
- Targeted dev loops: `pwsh ./dev.ps1 ui` | `pwsh ./dev.ps1 i18n` | `pwsh ./dev.ps1 updater`
- Tests (MTP / xUnit v3): `pwsh ./test.ps1 -Suite Unit -FilterClass '*Pattern*'` | `pwsh ./test.ps1 -Suite Headless`. Use `-LastFailed` with one suite and no filters.
- Core coverage ratchet: `pwsh ./coverage.ps1` (enforces line/branch baselines on `Cafe.Launcher.Core` + `Cafe.Launcher.Updater.Core`)
- Full local verification: `pwsh ./verify.ps1`. Add regression tests for behavior changes and report any checks left unverified.

## Non-Negotiable Invariants

1. **Zero-warning build**: `Directory.Build.props` enforces `TreatWarningsAsErrors=true`, `EnforceCodeStyleInBuild=true`, `MSBuildWarningsAsErrors=AVLN3001`, and `NuGetAuditMode=all`.
2. **Central Package Management & RID-free lockfiles**: Declare NuGet versions solely in `Directory.Packages.props`. Committed `packages.lock.json` files lock the RID-free `net10.0` graph; after any manual `-r` restore, restore RID-free lockfiles before committing. After adding, removing, or upgrading any production NuGet package, run `pwsh ./scripts/New-ThirdPartyNotices.ps1` and commit `THIRD-PARTY-NOTICES.md`.
3. **Localization contract**: Keep all four files in `src/Cafe.Launcher.UI/Resources/LauncherStrings*.resx` (`""`, `zh-Hans`, `zh-Hant`, `ja`) aligned in keys and format placeholders. Reference keys in C# via generated `Constants/LocalizationKeys` (never raw string literals in `T()`, `F()`, or `I18n[...]`). Run `pwsh ./dev.ps1 i18n` after editing `.resx` files.
4. **Data-root isolation & settings write ownership**: Derive all user paths from injected `LauncherDataRoot` (`src/Cafe.Launcher.Core/Services/LauncherDataRoot.cs`). Keep process-root resolution confined to the declared pre-DI/composition sites tested by `TestUserDataIsolationTests`. Read saved settings through `ILauncherSettingsService` and write exclusively through `ISavedSettingsWriter`.
5. **Security trust chain**: Preserve version/URL-prefix/tag/single-segment-filename validation in `LauncherReleaseTrustValidator` and integrity verification in `PackageIntegrity`. Reject any request involving game memory modification, process injection, or anti-cheat bypass.
6. **Local-only diagnostics & commits**: Diagnostic logs and crash snapshots stay strictly local (never add remote telemetry or log credentials, cookies, or URL query strings). Use Conventional Commits (Chinese description/body allowed).

## Context Pointers (Read When Touching That Area)

- **Main Avalonia UI, Material 3 tokens, or Fluent crash window**: read `docs/design/design-system.md` and `.agents/skills/material-design/SKILL.md`.
- **Architecture & module design**: read `docs/design/architecture.md` and `docs/design/adr/README.md`.
- **Settings writes, data paths, or JSON compatibility**: read `docs/design/adr/0002-storage.md`.
- **Build, test, coverage, or lockfile troubleshooting**: read `docs/dev/development.md`.
- **Adding or changing localized strings**: read `docs/dev/localization.md`.
- **Packaging, Inno Setup, Linux `.deb`/`.rpm`/AppImage, `libmpv`, or releasing**: read `docs/dev/release.md`. Run `release.ps1` only for an explicitly requested release; it commits, tags and pushes by default.
- **Documentation or user-visible behavior**: follow the maintenance checklist in `docs/README.md` and verify the affected examples against the UI, scripts, or tests.
