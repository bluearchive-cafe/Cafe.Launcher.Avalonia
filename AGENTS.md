# Repository Guidelines

.NET 10 / Avalonia 12 desktop launcher for Blue Archive (JP). Windows x64 is supported; Linux x64 is experimental.

## Read first

| Need | Source of truth |
| --- | --- |
| Documentation index | [Documentation map](docs/README.md) |
| Implementation rules & boundaries | [PROJECT_CONVENTIONS.md](PROJECT_CONVENTIONS.md) |
| Setup, commands, CI, dependencies, release | [Development guide](docs/DEVELOPMENT.md) |
| Domain behavior contracts | [CONTEXT.md](CONTEXT.md) |
| UI wording & four-language glossary | [UBIQUITOUS_LANGUAGE.md](UBIQUITOUS_LANGUAGE.md) |

This file is a router only; it owns no detailed rules. Update rules in their owning documents and keep links here accurate.

## Task router

| Task | Read before changing code |
| --- | --- |
| Architecture, DI, lifetimes, feature boundaries | [Conventions §2](PROJECT_CONVENTIONS.md#2-程序集与命名边界), [§7](PROJECT_CONVENTIONS.md#7-di-与生命周期) |
| Install, launch, repair, uninstall, settings, self-update | [Domain contracts](CONTEXT.md) |
| UI, XAML, styles, tokens, motion | [Conventions §4](PROJECT_CONVENTIONS.md#4-xaml-与视觉规范), [design specification](docs/design/design-system-spec.md), applicable skill in [.agents/skills/](.agents/skills/) |
| User-facing strings or translations | [Conventions §6](PROJECT_CONVENTIONS.md#6-本地化), [canonical terminology](UBIQUITOUS_LANGUAGE.md) |
| Unit / Headless tests & shared test facilities | [Conventions §8](PROJECT_CONVENTIONS.md#8-测试) |
| Dependencies, packaging, CI, release | [Development guide](docs/DEVELOPMENT.md), [toolchain table](PROJECT_CONVENTIONS.md#12-工具链与依赖) |
| Audit findings or accepted risks | [CODEBASE_AUDIT.md](CODEBASE_AUDIT.md) (the sole audit ledger) |
| Revisiting an established architecture decision | [ADR index](docs/design/adr/README.md) and the specific ADR |
| Documentation or user-facing behavior changes | [Documentation ownership](docs/DEVELOPMENT.md#文档职责); verify against current code and sync both languages in the companion `cafe-docs` workspace |

## Hard constraints

- Stay within existing assembly (`Core`, `UI`, host, `Updater.Core`, `Updater`) and feature boundaries.
- Add focused regression tests for behavior changes using the shared test facilities.
- Builds treat warnings (including `AVLN3001`) as errors. `build.ps1` builds only the launcher host graph; build the updater with `-IncludeUpdater` or `pwsh ./dev.ps1 updater`.
- Run all repository scripts with PowerShell 7 (`pwsh`), even from Bash. Prefer `pwsh ./test.ps1` so the five-minute hang guard stays active.
- Never add remote telemetry; diagnostic logs remain strictly local.
- Use Conventional Commits (Chinese description/body allowed). `release.ps1` commits, tags, and pushes—run it only for an intentional release.

## Working loop

1. Read the routed contracts and inspect the affected code and tests.
2. Make the smallest change that satisfies the contract; do not duplicate rules into this router.
3. Run focused checks first, then `pwsh ./verify.ps1` before review. Report what passed and what was not verified.
4. Update the owning documents in the same change per [documentation ownership](docs/DEVELOPMENT.md#文档职责), and update this router if any workflow entry point changes.

Keep historical ADRs and research records dated. Generated third-party notices, release notes, and the audit ledger follow their own maintenance workflows; prose edits do not create a new audit conclusion.
