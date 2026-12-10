# Cafe Launcher

[简体中文](README.md) | [English](README.en.md)

面向 Blue Archive 日服的社区第三方桌面启动器，基于 .NET 10 与 Avalonia 构建。它可以接管官方启动器已有的游戏目录，也可以从零安装，并在同一个窗口完成更新、修复、启动和卸载。

[![Stars](https://img.shields.io/github/stars/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&label=Stars)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia)
[![正式版](https://img.shields.io/github/v/release/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&color=3fb950&label=%E6%AD%A3%E5%BC%8F%E7%89%88)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/latest)
[![预发布版](https://img.shields.io/github/v/release/bluearchive-cafe/Cafe.Launcher.Avalonia?include_prereleases&style=flat-square&label=%E9%A2%84%E5%8F%91%E5%B8%83%E7%89%88)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases)
[![下载量](https://img.shields.io/github/downloads/bluearchive-cafe/Cafe.Launcher.Avalonia/total?style=flat-square&label=%E4%B8%8B%E8%BD%BD%E9%87%8F&logo=github)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases)<br/>
[![Build](https://img.shields.io/github/actions/workflow/status/bluearchive-cafe/Cafe.Launcher.Avalonia/build.yml?style=flat-square&label=Build)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/actions/workflows/build.yml)
![.NET 版本](https://img.shields.io/badge/.NET-10-512bd4?style=flat-square)
![仓库大小](https://img.shields.io/github/repo-size/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&color=3cb371)
[![主要语言](https://img.shields.io/github/languages/top/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/search?l=c%23)
[![License](https://img.shields.io/github/license/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square)](LICENSE)
[![支持平台](https://img.shields.io/badge/platform-Windows%20%7C%20macOS%20%7C%20Linux-2E7DF6?style=flat-square)](#平台与发行包)

[下载发行包](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases) | [使用文档](https://docs.bluearchive.cafe/cafe-launcher/) | [常见问题](https://docs.bluearchive.cafe/cafe-launcher/faq) | [反馈问题](https://docs.bluearchive.cafe/cafe-launcher/feedback)

> [!IMPORTANT]
> 本项目由社区维护，与 Nexon、Nexon Games、Yostar 及 Blue Archive 官方无隶属或合作关系。使用前请阅读[用户协议](TERMS.md)与[隐私政策](PRIVACY.md)。

![Cafe Launcher 主视觉](docs/assets/key-visual.png)

## 能力概览

| 能力 | 说明 |
| --- | --- |
| 游戏管理 | 复用官方游戏目录与安装清单；安装、增量更新、CRC64 修复、启动、终止游戏和卸载 |
| 下载控制 | 官方下载源与 Cafe 下载源；最多 10 个并发传输，支持暂停、继续、断点续传和限速 |
| 启动校验 | 可选本地文件清单、远程文件清单或不做检查；检查文件存在性与大小，内容完整性交给修复 |
| 汉化资源 | 使用八位大写字母的汉化 UID，在资源面板管理游戏文本、主线中配、图像视频三类资源 |
| 外观 | English、简体中文、繁體中文、日本語界面；主题、图片与视频背景、壁纸取色，改动可预览、保存或放弃 |
| 诊断与更新 | 本地日志查看与导出；Windows 与 Linux x64（AppImage、DEB、RPM、Arch）更新包按同一版本的 `SHA256SUMS` 校验，由独立更新助手或系统包管理器应用 |

设置、下载恢复记录和诊断日志保存在本机，日志不会自动上传；资源面板会将汉化 UID 与资源开关提交到蔚蓝咖啡厅服务端。启动器不修改游戏进程，也不向游戏注入代码。

## 平台与发行包

| 平台 | 架构与发行包 | 支持范围 |
| --- | --- | --- |
| Windows 10 1809+ / Windows 11 | x64；安装程序、便携 ZIP | 正式支持，含游戏启动、视频背景和应用内更新 |
| macOS | Apple Silicon；.app ZIP | 实验性；可安装、更新、修复游戏，暂不支持启动游戏 |
| Linux | x64；DEB、RPM、Arch 包、AppImage、tar.gz | 实验性；通过自行安装的 UMU / Proton 或 Wine 启动游戏，AppImage、DEB、RPM、Arch 支持应用内更新 |

Windows x64 主程序与更新助手以 Native AOT 发布，无需另行安装 .NET；macOS 与 Linux 发行包自带 .NET Runtime（Linux AppImage 另含独立 Native AOT 更新助手）。视频背景在 Windows x64、Linux x64 与 macOS Apple Silicon 版本中提供。Windows 与 Linux x64（AppImage、DEB、RPM、Arch）支持按 `SHA256SUMS` 校验并在应用内触发更新；macOS 与 Linux `tar.gz` 更新启动器时前往发布页手动安装。带预发布标签的版本用于测试，日常使用请选择最新稳定版。

Linux 的反作弊兼容性取决于发行版、运行器、Proton 和驱动。历史实机记录包含 Arch Linux + UMU 1.4.4 + UMU-Proton 10.0-4 + NTFS3 组合，不能据此保证其他组合或后续游戏版本可用。配置与排障见[兼容运行环境](https://docs.bluearchive.cafe/cafe-launcher/settings#兼容运行环境-仅-linux)，其中 MangoHud 为需自行安装、默认关闭的可选性能叠层。

## Windows 安全提示：SmartScreen 与智能应用控制

Windows 版发行包目前没有 Authenticode 代码签名。Microsoft Defender SmartScreen 可能显示“未知发布者”或“Windows 已保护你的电脑”；Windows 11 的智能应用控制（Smart App Control）可能直接阻止安装程序或 `Cafe.Launcher.exe`。这些提示基于签名与信誉，不表示检测到恶意代码。

- 仅从 [Releases](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases) 下载，并可用同一页面的 `SHA256SUMS` 核对文件完整性。
- SmartScreen 提供“更多信息”时，可展开后选择“仍要运行”。便携 ZIP 建议在解压前右键“属性”并勾选“解除锁定”。
- 智能应用控制通常不提供“仍要运行”。关闭它会降低系统对未签名和不受信任程序的防护，且重新开启通常需要重置或重装 Windows。
- 企业、学校或安全软件策略可能完全禁止未签名程序，上述步骤无法绕过。

完整步骤见[安装指南的 Windows 安全提示](https://docs.bluearchive.cafe/cafe-launcher/installation#windows-安全提示)。是否绕过系统提示或关闭安全功能由你自行决定并承担风险；维护者不建议为使用本应用而全局关闭 SmartScreen、智能应用控制或杀毒软件，也不对由此造成的系统损坏、数据丢失或账号问题负责。签名策略可能变化，以 Releases 说明为准。

## 下载与首次使用

1. 从 [Releases](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases) 下载对应平台的完整发行包。Windows 通常选择 `Cafe.Launcher_v<版本>_setup.exe`；便携版需完整解压后再运行 `Cafe.Launcher.exe`。安装程序可能触发 SmartScreen 或智能应用控制提示，请先阅读上一节。
2. 完成首次向导：欢迎、语言、用户协议与隐私政策、游戏安装路径、下载源、代理、确认。未同意协议不能继续；中文系统默认选择 Cafe 下载源，其他语言环境默认选择官方下载源。
3. 已有游戏时选择现有 `BlueArchive_JP` 目录；尚未安装时选择基础目录，确认最终路径为 `YostarGames/BlueArchive_JP` 后安装。
4. 游戏就绪后点击“开始游戏”（游戏启动中或运行中时主按钮切换为“终止游戏”）。主按钮右侧的菜单提供检查更新、打开游戏目录、修复、终止游戏、卸载等操作；桌面快捷方式支持 Windows 和 Linux（AppImage 需保留镜像文件）。

完整步骤见[安装与首次使用](https://docs.bluearchive.cafe/cafe-launcher/installation)。切换下载源后按提示修复，使文件与所选清单一致；两个启动器共用同一游戏目录时，避免同时操作文件。

| 要做的事 | 文档 |
| --- | --- |
| 修改语言、网络、路径、动态效果或配色 | [设置参考](https://docs.bluearchive.cafe/cafe-launcher/settings) |
| 下载、修复、启动和托盘操作 | [游戏操作](https://docs.bluearchive.cafe/cafe-launcher/operations) |
| 切换汉化资源、填写 UID | [资源面板](https://docs.bluearchive.cafe/cafe-launcher/resource-panel) |
| 删除游戏、启动器或用户数据 | [卸载与数据](https://docs.bluearchive.cafe/cafe-launcher/uninstall) |
| 排障与提交日志 | [常见问题](https://docs.bluearchive.cafe/cafe-launcher/faq)、[反馈指南](https://docs.bluearchive.cafe/cafe-launcher/feedback) |

## 与官方启动器的区别

双方兼容游戏目录中的 `manifest.json` 和 `game-launcher-config.json`，切换启动器无需重新下载完整游戏。Cafe Launcher 额外提供双下载源、下载控制、汉化资源面板、界面定制和本地诊断。

[官方启动器 v1.7.2 对比研究](docs/research/official-launcher-v1.7.2-comparison.md)记录了特定历史版本的静态分析，供了解协议与功能差异时参考；现行官方版本可能已有变化。

## 外观与背景

内置默认壁纸为 [めるき（Meruki）](https://www.pixiv.net/users/15737611)的[《初めてのゲーム》](https://www.pixiv.net/artworks/142932674)，版权归原作者，不在本项目 MIT 许可范围内。12 月 8 日彩蛋内置壁纸为 B 站 UP主 与星bot 的 Midori & Momoi [生日贺图](https://www.bilibili.com/opus/1279448041433071621)，已获原作者授权使用，版权归原作者，同样不在本项目 MIT 许可范围内。

远程背景来自官方启动器配置中的图片地址，按需下载到本机缓存，失败时回退到内置背景；版权归相应权利人，项目发行包不包含该图片。自定义图片、视频或文件夹由用户选择，不会上传或随项目分发，使用许可由用户自行确认。

Windows x64 以及 Linux、macOS 便携版随包提供视频运行库；Linux 系统安装包通过包管理器安装依赖。视频音量默认为 0，独立静音开关保留所选音量；最小化、隐藏到托盘时暂停，减少动态效果时暂停并显示首帧静帧。主题色使用视频封面或首帧，不随播放逐帧变化。外观修改即时预览，保存后持久化，放弃时恢复。格式与回退规则见[背景设置](https://docs.bluearchive.cafe/cafe-launcher/settings#背景)；动态效果位于“外观 → 主题与动效”，取色算法位于默认折叠的“高级配色”。仓库主视觉与发布横幅为项目制作的宣传物料。

## 数据与许可

启动器程序、用户数据和游戏目录彼此独立。卸载启动器保留游戏；在应用内卸载游戏默认删除整个游戏目录，包括清单外内容，操作前须核对确认范围。

| 平台 | 用户数据目录 |
| --- | --- |
| Windows | `%LOCALAPPDATA%\Cafe Launcher` |
| macOS | `~/Library/Application Support/Cafe Launcher` |
| Linux | `$XDG_DATA_HOME/cafe-launcher`；未设置有效绝对路径时使用 `~/.local/share/cafe-launcher` |

Linux 升级会尝试迁移同一数据主目录中的旧 `Cafe Launcher` 目录，保留目标已有内容和未能迁移的旧文件。清理前通过“设置 → 高级 → 打开数据目录”核对位置。

源码采用 [MIT License](LICENSE)，第三方组件许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。感谢 Avalonia、CommunityToolkit.Mvvm、Material.Icons.Avalonia 等开源项目，以及参与测试、翻译和反馈的贡献者。

## 开发与文档

安装 [global.json](global.json) 指定的 SDK 与 PowerShell 7 后执行：

```powershell
pwsh ./build.ps1
dotnet run --project ./src/Cafe.Launcher/Cafe.Launcher.csproj
```

环境、测试和验证见[开发指南](docs/DEVELOPMENT.md)。`build.ps1` 只构建启动器宿主引用图；独立更新助手需单独构建。

| 需要 | 入口 |
| --- | --- |
| 按使用、开发、设计和历史研究查找全部文档 | [文档导航](docs/README.md) |
| 环境、命令、验证、依赖与发布 | [开发指南](docs/DEVELOPMENT.md) |
| 程序集边界、编码、本地化、DI、测试与持久化规则 | [开发规范](PROJECT_CONVENTIONS.md) |
| 行为约束与四语言统一译名 | [领域契约](CONTEXT.md)、[术语表](UBIQUITOUS_LANGUAGE.md) |
| 决策依据、当前发现及已接受风险 | [架构决策](docs/design/adr/README.md)、[审计台账](CODEBASE_AUDIT.md) |
| 服务端发行元数据、公告与下载镜像 | [Cafe.Launcher.Backend](https://github.com/bluearchive-cafe/Cafe.Launcher.Backend)、[Cafe.Launcher.Downloads](https://github.com/bluearchive-cafe/Cafe.Launcher.Downloads) |
| 编码代理的任务入口 | [AGENTS.md](AGENTS.md) |
