# 贡献指南

感谢你对 Cafe Launcher 的兴趣！无论是修复 Bug、改进交互体验、完善多语言翻译还是补充文档，都非常欢迎通过 Pull Request 参与贡献。

## 开始之前

- 请先阅读 [架构设计](docs/design/architecture.md) 与 [本地开发与测试指南](docs/dev/development.md)，了解项目模块分层与常用脚本。
- 提交前请确认你有权按 [MIT License](LICENSE) 提供所贡献的代码或文档。引入第三方内容时请保留原许可与署名。
- 安装、使用和排障说明由[外部文档站](https://docs.bluearchive.cafe/cafe-launcher/)维护。修订这些内容请使用对应页面的编辑入口。
- 涉及较大架构或行为变更前，建议先在 [GitHub Issues](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/issues) 或 [Discussions](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/discussions) 沟通方案，避免重复返工。
- **范围边界**：本仓库不接受涉及游戏内存修改、进程注入、篡改客户端或绕过反作弊机制的改动。

## 开发环境要求

- **.NET SDK**：版本由根目录 [global.json](global.json) 固定。
- **PowerShell 7 (`pwsh`)**：仓库构建、测试、覆盖率与本地化契约脚本均基于 `pwsh`。
- **Native AOT 工具链（仅 Release 发布校验需要）**：
  - Windows：Visual Studio C++ 桌面开发工具链（MSVC）。
  - Linux：`clang` 与 `zlib1g-dev` 等原生链接依赖（详见 `.github/workflows/release.yml`）。

## 开发与提交流程

1. Fork 本仓库并从 `main` 创建功能分支（建议使用清晰前缀，如 `feat/...`、`fix/...`、`docs/...`）；提交信息遵循 Conventional Commits（允许中文描述，如 `fix(storage): ...`、`docs: ...`）。
2. 在本地完成开发，按改动范围运行快速反馈脚本：
   - 界面与样式改动：`pwsh ./dev.ps1 ui`
   - 多语言 `.resx` 改动：`pwsh ./dev.ps1 i18n`（详见 [多语言本地化指南](docs/dev/localization.md)）
   - 自更新相关改动：`pwsh ./dev.ps1 updater`
3. 推送前运行完整验证入口，确保与 CI 门禁一致：
   ```powershell
   pwsh ./verify.ps1
   ```
4. 功能变化或缺陷修复请附针对性的回归测试，并按[文档维护说明](docs/README.md#维护文档时)更新受影响的指南。发起 Pull Request 时说明改动原因、影响范围、已通过的检查与未验证项；界面改动建议附前后截图。

## 必须遵守的仓库硬约束

详细规范由各自专题文档维护，提交 PR 前请确认满足以下核心底线：

- **构建与依赖**：零警告构建（含 `AVLN3001` 与全量 `NuGetAudit`）；集中包管理且保持无 RID `packages.lock.json`；变更生产依赖后同步更新 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) 与版本表。详见[开发与依赖规范](docs/dev/development.md#4-依赖管理与-nuget-锁文件规则)。
- **测试与覆盖率**：`Core` 与 `Updater.Core` 受 `coverage.ps1` 行/分支覆盖率棘轮约束；所有测试通过 `LauncherDataRoot` 严格隔离数据目录。详见[测试与覆盖率规范](docs/dev/development.md#3-测试与覆盖率规范)。
- **多语言契约**：四套 `.resx` 键集合与占位符完全对齐，C# 须通过生成的 `LocalizationKeys` 引用。详见[多语言本地化指南](docs/dev/localization.md)。
- **存储、安全与隐私**：设置写入统一走 `ISavedSettingsWriter`（见 [ADR-0002](docs/design/adr/0002-storage.md)）；严禁绕过自更新信任链校验与完整性复核（见 [ADR-0001](docs/design/adr/0001-standalone-native-aot-updater.md)）；日志与崩溃快照仅存本机，禁止遥测或记录敏感凭据。
- **界面与主题边界**：主界面遵循 Material 3 令牌体系，独立崩溃报告窗口遵循局部 Fluent 资源隔离。详见[界面与 XAML 规范](docs/design/design-system.md)。
