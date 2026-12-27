# Cafe Launcher

[简体中文](README.md) | [English](README.en.md)

面向 Blue Archive 日服的社区桌面启动器，基于 .NET 10 与 Avalonia 构建。可直接接管官方启动器已有的游戏目录或从零安装，在一个窗口内完成更新、修复、启动、汉化资源管理与外观定制。

[![Stars](https://img.shields.io/github/stars/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&label=Stars)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia)
[![正式版](https://img.shields.io/github/v/release/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&color=3fb950&label=%E6%AD%A3%E5%BC%8F%E7%89%88)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/latest)
[![预发布版](https://img.shields.io/github/v/release/bluearchive-cafe/Cafe.Launcher.Avalonia?include_prereleases&style=flat-square&label=%E9%A2%84%E5%8F%91%E5%B8%83%E7%89%88)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases)
[![下载量](https://img.shields.io/github/downloads/bluearchive-cafe/Cafe.Launcher.Avalonia/total?style=flat-square&label=%E4%B8%8B%E8%BD%BD%E9%87%8F&logo=github)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases)<br/>
[![Build](https://img.shields.io/github/actions/workflow/status/bluearchive-cafe/Cafe.Launcher.Avalonia/build.yml?style=flat-square&label=Build)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/actions/workflows/build.yml)
![.NET 版本](https://img.shields.io/badge/.NET-10-512bd4?style=flat-square)
[![License](https://img.shields.io/github/license/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square)](LICENSE)
[![支持平台](https://img.shields.io/badge/platform-Windows%20%7C%20macOS%20%7C%20Linux-2E7DF6?style=flat-square)](#平台支持)

[下载发行包](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases) | [使用文档](https://docs.bluearchive.cafe/cafe-launcher/) | [常见问题](https://docs.bluearchive.cafe/cafe-launcher/faq) | [反馈问题](https://docs.bluearchive.cafe/cafe-launcher/feedback)

> [!IMPORTANT]
> 本项目由社区维护，与 Nexon、Nexon Games、Yostar 及 Blue Archive 官方无隶属或合作关系。使用前请阅读[用户协议](TERMS.md)与[隐私政策](PRIVACY.md)。

![Cafe Launcher 主视觉](docs/assets/key-visual.png)

## 核心特性

- **兼容官方目录**：直接复用官方启动器的 `manifest.json` 与 `game-launcher-config.json`，支持安装、增量更新、CRC64 修复、启动、终止游戏与卸载，切换启动器无需重新下载游戏。
- **双下载源与传输控制**：提供官方下载源与 Cafe 下载源；支持最多 10 并发、暂停与继续、断点续传、限速，以及本地文件清单、远程文件清单或不做检查三种启动校验策略。
- **汉化资源管理**：使用八位大写字母的汉化 UID，在资源面板管理游戏文本、主线中配、图像视频三类汉化资源。
- **自定义外观**：内置 English、简体中文、繁體中文、日本語界面；支持主题切换、图片与视频背景、壁纸取色，所有改动可实时预览、保存或放弃。
- **本地优先与安全更新**：设置、下载恢复记录和诊断日志仅存本机且不自动上传（仅资源面板会将汉化 UID 与资源开关提交至蔚蓝咖啡厅服务端）；启动器不修改或注入游戏进程。Windows 与 Linux x64（AppImage、DEB、RPM、Arch）支持基于 `SHA256SUMS` 校验的应用内更新。

## 平台支持

| 平台 | 发行包 | 支持范围 |
| --- | --- | --- |
| Windows 10 1809+ / 11 (x64) | 安装程序、便携 ZIP | **正式支持**。Native AOT 发布（免装 .NET），支持启动游戏、视频背景与应用内更新 |
| Linux (x64) | DEB、RPM、Arch、AppImage、tar.gz | **实验性**。通过自备 UMU / Proton 或 Wine 启动游戏；AppImage、DEB、RPM、Arch 支持应用内更新 |
| macOS (Apple Silicon) | `.app` ZIP | **实验性**。可安装、更新、修复游戏及使用视频背景，暂不支持启动游戏 |

> 日常使用请选择最新稳定版；带预发布标签的版本仅供测试。macOS 与 Linux `tar.gz` 请前往发布页手动更新。

## 快速开始

1. 从 [Releases](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases) 下载对应平台的最新稳定版（Windows 推荐 `Cafe.Launcher_v<版本>_setup.exe`，便携 ZIP 请完整解压后再运行 `Cafe.Launcher.exe`）。
2. 按首次向导完成语言、协议确认、游戏路径、下载源与代理配置。已有游戏时选择现有 `BlueArchive_JP` 目录；全新安装时选择基础目录并确认最终路径为 `YostarGames/BlueArchive_JP`。
3. 游戏就绪后点击“开始游戏”（启动中或运行中时切换为“终止游戏”）；检查更新、修复、打开游戏目录与卸载位于主按钮右侧菜单。

安装、更新或修复期间，可在任务卡片勾选「完成后启动游戏」。主界面「开始游戏」左侧的时钟图标在悬停时显示今日游玩时长，点击打开独立的游戏报告面板查看累计时长、条形图和最近 10 条任务记录；「设置 → 游戏」管理记录开关。图表可切换近 24 小时、7 天或 30 天，展开「时长明细」可查看每小时或每天的时长。旧版没有时间戳的记录仅计入累计时长。在「下载与网络」检测连接，在「高级」选择文件夹导入或导出 `Cafe.preferences.json`。使用文件夹壁纸时，右键标题栏可切换到下一张。

详细操作请参阅用户文档：[安装与首次使用](https://docs.bluearchive.cafe/cafe-launcher/installation) | [游戏操作](https://docs.bluearchive.cafe/cafe-launcher/operations) | [设置参考](https://docs.bluearchive.cafe/cafe-launcher/settings) | [资源面板](https://docs.bluearchive.cafe/cafe-launcher/resource-panel) | [卸载与数据](https://docs.bluearchive.cafe/cafe-launcher/uninstall)

### Windows 安全提示

Windows 发行包目前没有 Authenticode 代码签名，可能触发 Microsoft Defender SmartScreen（“未知发布者”）或 Windows 11 智能应用控制（Smart App Control）拦截。这源于签名与信誉策略，不代表检测到恶意代码：

- 请仅从 [Releases](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases) 下载，并使用同版本的 `SHA256SUMS` 核对文件完整性。
- SmartScreen 提示时可展开“更多信息”并选择“仍要运行”；便携 ZIP 建议解压前在文件“属性”中勾选“解除锁定”。
- 智能应用控制通常不提供“仍要运行”，关闭后会降低系统防护且重新开启通常需要重置系统。是否绕过提示由用户自行决定，维护者不建议为此全局关闭安全防护。

完整说明见[安装指南的 Windows 安全提示](https://docs.bluearchive.cafe/cafe-launcher/installation#windows-安全提示)。

## 更多说明

<details>
<summary>Linux 兼容运行环境说明</summary>

Linux 的反作弊兼容性取决于发行版、运行器、Proton 版本和驱动。历史实机测试覆盖 Arch Linux + UMU 1.4.4 + UMU-Proton 10.0-4 + NTFS3 组合，不能据此保证其他组合或后续游戏版本可用。配置、MangoHud 可选叠层与排障见[兼容运行环境](https://docs.bluearchive.cafe/cafe-launcher/settings#兼容运行环境-仅-linux)。

</details>

<details>
<summary>壁纸版权、视频背景与外观说明</summary>

- **内置默认壁纸**：[めるき（Meruki）](https://www.pixiv.net/users/15737611) 的 [《初めてのゲーム》](https://www.pixiv.net/artworks/142932674)，版权归原作者，不在本项目 MIT 许可范围内。
- **12 月 8 日彩蛋壁纸**：B 站 UP主 与星bot 的 Midori & Momoi [生日贺图](https://www.bilibili.com/opus/1279448041433071621)，已获原作者授权使用，版权归原作者，同样不在本项目 MIT 许可范围内。
- **远程与自定义媒体**：远程背景来自官方配置地址，按需缓存到本机，发行包不包含该图片；自定义图片、视频或文件夹仅在本地读取，不会上传。
- **视频背景**：Windows x64 及 Linux / macOS 便携包随包提供视频运行库，Linux 系统包通过包管理器声明依赖。默认音量为 0（独立静音开关会保留音量）；最小化、隐藏到托盘或窗口失去焦点时暂停，开启减少动态效果时暂停并显示首帧静帧；主题色取自视频封面或首帧。详见[背景设置](https://docs.bluearchive.cafe/cafe-launcher/settings#背景)。

</details>

<details>
<summary>用户数据目录与卸载范围</summary>

启动器程序、用户数据和游戏目录彼此独立：卸载启动器会保留游戏，而在应用内卸载游戏默认会删除整个游戏目录（含文件清单外内容），操作前请核对确认范围。

| 平台 | 用户数据目录 |
| --- | --- |
| Windows | `%LOCALAPPDATA%\Cafe Launcher` |
| macOS | `~/Library/Application Support/Cafe Launcher` |
| Linux | `$XDG_DATA_HOME/cafe-launcher`（未设置有效绝对路径时为 `~/.local/share/cafe-launcher`） |

Linux 升级时会自动尝试迁移同目录下的旧 `Cafe Launcher` 目录并保留已有内容。清理前可通过“设置 → 高级 → 打开数据目录”核对位置。

</details>

<details>
<summary>与官方启动器的差异研究</summary>

切换启动器后，若更改了下载源，请按提示执行修复以使文件与所选清单一致；两个启动器共用同一游戏目录时避免同时操作文件。历史版本协议与功能对比见[官方启动器 v1.7.2 对比研究](docs/research/official-launcher-v1.7.2-comparison.md)（现行官方版本可能已有变化）。

</details>

## 参与开发

安装 [global.json](global.json) 指定的 .NET SDK 与 PowerShell 7 后，在仓库根目录运行：

```powershell
pwsh ./build.ps1
dotnet run --project ./src/Cafe.Launcher/Cafe.Launcher.csproj
```

`build.ps1` 默认构建启动器宿主引用图；传 `-IncludeUpdater` 可同时构建独立更新助手，或运行 `pwsh ./dev.ps1 updater` 构建助手并跑更新测试。Debug 启动默认使用独立单实例后缀，不会唤醒已安装的生产启动器；VS Code 与 Rider/Visual Studio 调试配置已预置隔离环境变量。完整环境要求、调试隔离、测试与验证流程见[开发指南](docs/DEVELOPMENT.md)。

<details>
<summary>仓库文档与相关项目索引</summary>

| 需要 | 入口 |
| --- | --- |
| 按使用、开发、设计与历史研究查找文档 | [文档导航](docs/README.md) |
| 环境、命令、验证、依赖与发布 | [开发指南](docs/DEVELOPMENT.md) |
| 程序集边界、编码、本地化、DI 与测试规范 | [开发规范](PROJECT_CONVENTIONS.md) |
| 行为契约与四语言术语表 | [领域契约](CONTEXT.md)、[术语表](UBIQUITOUS_LANGUAGE.md) |
| 架构决策与审计台账 | [ADR 索引](docs/design/adr/README.md)、[审计台账](CODEBASE_AUDIT.md) |
| 编码代理任务路由 | [AGENTS.md](AGENTS.md) |
| 服务端元数据、公告与下载镜像 | [Cafe.Launcher.Backend](https://github.com/bluearchive-cafe/Cafe.Launcher.Backend)、[Cafe.Launcher.Downloads](https://github.com/bluearchive-cafe/Cafe.Launcher.Downloads) |

</details>

## 许可与致谢

本项目源码采用 [MIT License](LICENSE)，第三方组件许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。感谢 Avalonia、CommunityToolkit.Mvvm、Material.Icons.Avalonia 等开源项目，以及所有参与测试、翻译和反馈的贡献者。
