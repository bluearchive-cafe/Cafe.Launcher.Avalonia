# 打包与发版流程

本文档说明 Cafe Launcher 的多平台分发包构建方式、版本号规范、`release.ps1` 本地发版准备以及 CI 自动发布流水线。

## 1. 支持的分发目标与产物形态

发版构建由 [scripts/Build-Distribution.ps1](../../scripts/Build-Distribution.ps1) 与 [.github/workflows/release.yml](../../.github/workflows/release.yml) 驱动，当前支持的 RID 为 `win-x64` 与 `linux-x64`：

| 平台 | 产物形态 | 关键配置与脚本 |
| --- | --- | --- |
| **Windows (`win-x64`)** | Inno Setup 7 安装程序（`.exe`）<br/>便携版压缩包（`.zip`） | [installer/windows/Cafe.Launcher.iss](../../installer/windows/Cafe.Launcher.iss)<br/>[scripts/New-WindowsInstaller.ps1](../../scripts/New-WindowsInstaller.ps1)<br/>[scripts/Test-WindowsPublishOutput.ps1](../../scripts/Test-WindowsPublishOutput.ps1) |
| **Linux (`linux-x64`)** | `AppImage`、Debian/Ubuntu (`.deb`)、Fedora/RPM (`.rpm`)、便携版 (`.tar.gz`)、Arch (`.pkg.tar.zst`) | [Linux 打包脚本](../../scripts/Distribution/Package-LinuxDistribution.ps1)<br/>[Arch 构建配方](../../installer/linux/arch/PKGBUILD) |

### 原生构建与运行时约束

- **Windows Native AOT**：Release 配置下，主程序与 `Cafe.Launcher.Updater` 在 `win-x64` 均启用 `PublishAot=true`，必须在 Windows 主机上执行发布。
- **Linux Native AOT（更新助手）**：`Cafe.Launcher.Updater` 在 `linux-x64` Release 同样启用 `PublishAot=true`（非单文件托管包），避免替换后无法重新打开托管束。
- **可复现时间戳**：`Build-Distribution.ps1` 自动以 `HEAD` 提交时间作为 `SOURCE_DATE_EPOCH`。
- **许可声明**：发行包须附带 [LICENSE](../../LICENSE) 和 [THIRD-PARTY-NOTICES.md](../../THIRD-PARTY-NOTICES.md)。Linux 元数据使用 `MIT` 标识本项目许可，随附第三方组件保留各自的许可。
- **代码签名与人工验证边界**：Windows 发行包当前未附带 Authenticode 代码签名，发布后以 `SHA256SUMS` 校验完整性；高 DPI 缩放、屏幕阅读器与实机视频播放留存仍需人工复核。
- **视频运行时**：为保留 LGPL 组件的可替换性，动态加载 ABI 兼容的 `libmpv`，应用运行时不自动下载原生库。
  - Windows：`libmpv/win-x64/libmpv-2.dll` 随包提供，保留[来源声明](../../native/libmpv/NOTICE.md)、清单与许可文本。
  - Linux：系统包依赖发行版提供的 `libmpv`；AppImage 和 `.tar.gz` 通过[还原脚本](../../scripts/Restore-UnixVideoRuntime.ps1)组装便携运行时。CI 校验 `.tar.gz` 内的共享库白名单，并在缺少 ALSA 和 VA-API 的容器中验证回退行为。

## 2. 版本号约定

版本号的单一事实源位于 `src/Cafe.Launcher/Cafe.Launcher.csproj` 的 `<VersionPrefix>`，并与 `installer/linux/arch/PKGBUILD`、`.SRCINFO` 保持同步：

- **常规语义版本**：`MAJOR.MINOR.PATCH`（如 `2.0.0`），发布至稳定更新通道。
- **预发布版本**：携带 `alpha`、`beta` 或 `rc` 标签（如 `2.0.0-alpha.1`、`2.0.0-beta.2`），自动识别为测试预发布版本。
- **稳定代号版本**：使用非测试连字符标签（如 `2.0.0-nexon`），处于稳定更新通道。

## 3. 准备发布说明和横幅

[CHANGELOG_RELEASE.md](../../CHANGELOG_RELEASE.md) 仅保留当前版本的发布说明。应用内查看器和 GitHub Release 共用这份内容。准备新版本时，请同时更新以下文件：

1. 发布说明中只保留一个 `## v<版本>` 标题。正文说明用户能看到的变化、操作方式和升级注意事项，保留 `> [!WARNING]` 提示。
2. 工程细节放在文件末尾唯一的 `<details>` 块中。`<summary>` 后空一行，再写 Markdown 列表。应用内渲染测试要求至少五条有内容的条目，每条至少 20 个字符。
3. 将 16:9、宽度 1920–2400 像素的 PNG 存为 `docs/assets/release-banners/v<版本>.png`。在发布说明中引用 `https://raw.githubusercontent.com/bluearchive-cafe/Cafe.Launcher.Avalonia/v<版本>/docs/assets/release-banners/v<版本>.png`，两处版本必须一致。

约束见[发布说明测试](../../tests/Cafe.Launcher.Tests/ReleaseChangelogContractTests.cs)、[横幅测试](../../tests/Cafe.Launcher.Tests/ReleaseBannerContractTests.cs)和[应用内渲染测试](../../tests/Cafe.Launcher.HeadlessTests/RemoteMarkdownViewHeadlessTests.cs)。普通开发期间也会执行这些测试，请保留当前版本的文件。

## 4. 预览与发版

> [!WARNING]
> [release.ps1](../../release.ps1) 默认创建提交、附注标签并推送至 `origin`。仅预览时使用 `-DryRun`。`-SkipPush` 仍会写文件、提交并创建本地标签。

1. 确定目标版本。`patch` 递增补丁号并去掉预发布后缀；发布下一个 Alpha、Beta 或 RC 时请传完整版本号。
2. **先提交发布说明和横幅**。脚本会检查已跟踪文件有无未提交的更改，自动提交的范围仅包括主项目版本文件、Arch `PKGBUILD` 和 `.SRCINFO`。预览也要求工作区中的已跟踪文件干净。
3. 以 `2.0.0-beta.1` 为例，先运行 `pwsh ./release.ps1 2.0.0-beta.1 -DryRun`，核对版本、标签和正文。预览不检查横幅尺寸。
4. 确认发版后，运行 `pwsh ./release.ps1 2.0.0-beta.1 -SkipPush` 在本地准备版本提交与标签。此时项目版本应与发布说明、横幅一致。运行 `pwsh ./verify.ps1`，任何检查失败都应停止发布。
5. 验证通过后，确认本地标签指向待发布的 `HEAD`，再按脚本输出的 `git push --atomic` 命令推送分支和该标签。此步骤会触发发布工作流。

## 5. CI 自动构建与发布流水线

当 `v*` tag 推送到 GitHub 后，`.github/workflows/release.yml` 自动执行：

1. 分别在 `ubuntu-24.04` 与 Windows Runner 上构建并打包对应平台产物（同时固定校验 `appimagetool`、`type2-runtime` 与 Inno Setup 7 的来源与哈希）。
2. 执行平台级冒烟测试：包括 Linux `.deb` / `.rpm` / AppImage 验证、便携 `libmpv` 白名单及无 ALSA/VA 容器回退测试，以及 Windows 发布产物与安装器验证。
3. 生成校验清单并在源码仓库与分发仓库（`bluearchive-cafe/Cafe.Launcher.Avalonia_Release`）创建对应 GitHub Release 及产物。

## 6. 本地试打包（不发版）

如需仅在本地验证打包产出，可直接调用 `Build-Distribution.ps1`（产物输出至 `artifacts/distribution/`，锁文件会在结束后自动恢复）：

```powershell
# Windows 本地试打便携包
pwsh ./scripts/Build-Distribution.ps1 -Rids win-x64

# 仅验证 Windows 安装器编译（需已安装 Inno Setup 7）
pwsh ./scripts/New-WindowsInstaller.ps1
```
