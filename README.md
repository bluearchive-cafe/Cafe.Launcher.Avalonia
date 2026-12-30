# Cafe Launcher

[简体中文](README.md) | [English](README.en.md)

面向《Blue Archive》（日服）的开源社区桌面启动器，基于 .NET 10 与 Avalonia 12 构建。可直接接管官方启动器已有的游戏目录或从零安装，在一个窗口内完成更新、修复、启动、汉化资源管理与外观定制。

[![Stars](https://img.shields.io/github/stars/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&label=Stars)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia)
[![正式版](https://img.shields.io/github/v/release/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&color=3fb950&label=%E6%AD%A3%E5%BC%8F%E7%89%88)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/latest)
[![预发布版](https://img.shields.io/github/v/release/bluearchive-cafe/Cafe.Launcher.Avalonia?include_prereleases&style=flat-square&label=%E9%A2%84%E5%8F%91%E5%B8%83%E7%89%88)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases)
[![下载量](https://img.shields.io/github/downloads/bluearchive-cafe/Cafe.Launcher.Avalonia/total?style=flat-square&label=%E4%B8%8B%E8%BD%BD%E9%87%8F&logo=github)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases)<br/>
[![Build](https://img.shields.io/github/actions/workflow/status/bluearchive-cafe/Cafe.Launcher.Avalonia/build.yml?style=flat-square&label=Build)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/actions/workflows/build.yml)
![.NET 版本](https://img.shields.io/badge/.NET-10-512bd4?style=flat-square)
[![License](https://img.shields.io/github/license/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square)](LICENSE)
[![支持平台](https://img.shields.io/badge/platform-Windows%20%7C%20Linux-2E7DF6?style=flat-square)](#平台支持)

[下载发行包](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases) | [使用文档](https://docs.bluearchive.cafe/cafe-launcher/) | [常见问题](https://docs.bluearchive.cafe/cafe-launcher/faq) | [反馈问题](https://docs.bluearchive.cafe/cafe-launcher/feedback)

> [!IMPORTANT]
> 本项目由社区独立维护，与 Nexon、Nexon Games、Yostar 及《Blue Archive》官方无隶属或合作关系。使用前请阅读[用户协议](TERMS.md)与[隐私政策](PRIVACY.md)。

![Cafe Launcher 主视觉](docs/assets/key-visual.png)

## 核心特性

- **兼容官方游戏目录**：直接沿用官方启动器的 `manifest.json` 与 `game-launcher-config.json`，支持全新安装、增量更新、CRC64 完整性修复、启动/终止游戏与卸载；与官方启动器切换无需重复下载游戏本体。
- **双下载源与精细传输控制**：内置「官方下载源」与「Cafe 下载源」；支持最高 10 并发、暂停/继续、断点续传、下载限速，以及本地清单、远程清单或不校验三种启动前校验策略。
- **汉化资源管理**：在资源面板输入 8 位大写字母汉化 UID，统一管理游戏文本、主线中配与图像视频三类汉化资源开关。
- **Material 3 外观与多语言**：内置简体中文、繁體中文、English、日本語界面；支持主题模式、图片/文件夹/视频背景与壁纸动态取色，设置修改支持实时预览、保存或放弃。
- **游玩记录与任务控制**：任务期间可勾选「完成后启动游戏」；主界面时钟图标悬停查看今日时长，点击打开独立游戏报告（累计时长、24 小时 / 7 天 / 30 天条形图、时长明细与最近 10 条任务记录）。
- **本地优先与可验证自更新**：设置、下载恢复记录与诊断日志仅保存于本机且不自动上传（仅资源面板会向蔚蓝咖啡厅服务端提交汉化 UID 与资源开关）；不修改、不注入游戏进程。Windows 与 Linux x64（AppImage、DEB、RPM、Arch）支持基于 `SHA256SUMS` 校验的应用内更新。

## 平台支持

| 平台 | 发行包 | 支持状态 |
| --- | --- | --- |
| Windows 10 1809+ / 11 (x64) | 安装程序 (`setup.exe`)、便携压缩包 (`.zip`) | **正式支持**。Native AOT 独立发布（免装 .NET），完整支持游戏启动、视频背景与应用内更新 |
| Linux (x64) | DEB、RPM、Arch、AppImage、tar.gz | **实验性**。通过自备 UMU / Proton 或 Wine 启动游戏；AppImage、DEB、RPM、Arch 支持应用内更新 |

> 日常使用请选择最新稳定版；带预发布标签的版本仅供测试。Linux `tar.gz` 请前往 Releases 页面手动覆盖更新。

## 快速开始

1. 从 [Releases](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases) 下载对应平台的最新稳定版：Windows 推荐 `Cafe.Launcher_v<版本>_setup.exe`；便携 ZIP 请完整解压后再运行 `Cafe.Launcher.exe`。
2. 按首次启动向导完成语言、协议确认、游戏路径、下载源与代理配置：
   - **接管已有游戏**：选择现有的 `BlueArchive_JP` 目录。
   - **全新安装**：选择基础目录并确认最终路径为 `YostarGames/BlueArchive_JP`。
3. 就绪后点击**开始游戏**（启动或运行中自动切换为**终止游戏**）；检查更新、修复、打开游戏目录与卸载位于主按钮右侧菜单。

常用快捷操作：
- **游玩统计**：在「设置 → 游戏」开关游玩与任务记录；点击主按钮左侧时钟图标查看独立游戏报告（旧版无时间戳记录仅计入累计时长）。
- **连接检测与配置迁移**：在「设置 → 下载与网络」检测下载源连接；在「设置 → 高级」按文件夹导入或导出 `Cafe.preferences.json`。
- **壁纸轮换**：使用文件夹壁纸时，右键标题栏可直接切换下一张。

完整使用说明见在线文档：[安装与首次使用](https://docs.bluearchive.cafe/cafe-launcher/installation) | [游戏操作](https://docs.bluearchive.cafe/cafe-launcher/operations) | [设置参考](https://docs.bluearchive.cafe/cafe-launcher/settings) | [资源面板](https://docs.bluearchive.cafe/cafe-launcher/resource-panel) | [卸载与数据](https://docs.bluearchive.cafe/cafe-launcher/uninstall)

### Windows 安全提示

Windows 发行包当前未附带 Authenticode 代码签名，可能触发 Microsoft Defender SmartScreen（“未知发布者”）或 Windows 11 智能应用控制（Smart App Control）拦截。这属于签名与信誉策略提示，并非检测到恶意代码：

- 请仅从官方 [Releases](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases) 下载，并使用同版本 `SHA256SUMS` 校验文件完整性。
- 遇到 SmartScreen 提示时，可点击「更多信息」→「仍要运行」；便携 ZIP 建议解压前在文件属性中勾选「解除锁定」。
- 智能应用控制通常不提供放行选项，关闭后会降低系统防护且重新开启往往需要重置系统。是否放行由使用者自行决定，维护者不建议为此全局关闭系统安全防护。

详见[安装指南：Windows 安全提示](https://docs.bluearchive.cafe/cafe-launcher/installation#windows-安全提示)。

## 更多说明

<details>
<summary>Linux 兼容运行环境</summary>

Linux 下的反作弊兼容性取决于发行版、运行器、Proton 版本与显卡驱动。历史实机验证组合为 Arch Linux + UMU 1.4.4 + UMU-Proton 10.0-4 + NTFS3，不能保证其他组合或后续游戏版本同样可用。配置、可选 MangoHud 叠层与排障见[兼容运行环境](https://docs.bluearchive.cafe/cafe-launcher/settings#兼容运行环境-仅-linux)。

</details>

<details>
<summary>壁纸版权、视频背景与外观行为</summary>

- **内置默认壁纸**：[めるき（Meruki）](https://www.pixiv.net/users/15737611) 的 [《初めてのゲーム》](https://www.pixiv.net/artworks/142932674)，版权归原作者，不适用本项目 MIT 许可。
- **12 月 8 日彩蛋壁纸**：B 站 UP 主「与星bot」的 Midori & Momoi [生日贺图](https://www.bilibili.com/opus/1279448041433071621)，已获原作者授权使用，版权归原作者，同样不适用本项目 MIT 许可。
- **远程与自定义媒体**：远程背景按需从官方配置地址获取并本地缓存，不随发行包分发；自定义图片、视频或文件夹仅在本地读取，绝不上传。
- **视频背景**：Windows x64 与 Linux 便携包随包提供 libmpv 运行库，Linux 系统包由包管理器声明依赖。默认音量为 0（独立静音开关保留音量设置）；窗口最小化、隐藏至托盘或失焦时自动暂停，开启「减少动态效果」时暂停并停留在首帧；主题取色来源于视频封面或首帧。详见[背景设置](https://docs.bluearchive.cafe/cafe-launcher/settings#背景)。

</details>

<details>
<summary>用户数据目录与卸载边界</summary>

启动器程序、用户数据与游戏目录三者相互独立：卸载启动器会保留游戏文件；在应用内执行「卸载游戏」默认删除整个游戏目录（含清单外文件），执行前请核对确认提示中的删除范围。

| 平台 | 用户数据目录 |
| --- | --- |
| Windows | `%LOCALAPPDATA%\Cafe Launcher` |
| Linux | `$XDG_DATA_HOME/cafe-launcher`（未设置有效绝对路径时为 `~/.local/share/cafe-launcher`） |

Linux 升级时会自动尝试迁移同目录下的旧 `Cafe Launcher` 目录并保留原有内容。清理数据前可通过「设置 → 高级 → 打开数据目录」核对实际路径。

</details>

<details>
<summary>与官方启动器共用游戏目录</summary>

在启动器间切换且更换了下载源时，请按提示执行「修复」以使本地文件与所选清单保持一致；请勿让两个启动器同时操作同一游戏目录。

</details>

## 参与开发

安装 [global.json](global.json) 指定的 .NET 10 SDK 与 PowerShell 7 后，在仓库根目录运行：

```powershell
pwsh ./build.ps1
dotnet run --project ./src/Cafe.Launcher/Cafe.Launcher.csproj
```

- `build.ps1` 默认仅构建启动器宿主引用图；传入 `-IncludeUpdater` 可一并构建独立更新助手，或运行 `pwsh ./dev.ps1 updater` 构建助手并运行更新单元测试。
- Debug 构建默认使用独立单实例后缀，不会唤醒本机已安装的生产启动器；VS Code 与 Visual Studio / Rider 调试配置已内置隔离实例环境变量。
- 完整环境要求、数据隔离、测试套件、打包与发布流程见[开发指南](docs/DEVELOPMENT.md)。

<details>
<summary>仓库文档与关联项目</summary>

| 需求 | 入口 |
| --- | --- |
| 按角色与任务查找仓库全部文档 | [文档导航](docs/README.md) |
| 环境准备、构建、测试、依赖与发布 | [开发指南](docs/DEVELOPMENT.md) |
| 程序集边界、编码、本地化、DI 与测试规范 | [开发规范](PROJECT_CONVENTIONS.md) |
| 领域行为契约与四语言术语表 | [领域契约](CONTEXT.md)、[术语表](UBIQUITOUS_LANGUAGE.md) |
| 架构决策与当前审计台账 | [ADR 索引](docs/design/adr/README.md)、[审计台账](CODEBASE_AUDIT.md) |
| 编码代理任务路由 | [AGENTS.md](AGENTS.md) |
| 服务端元数据代理、公告与下载镜像 | [Cafe.Launcher.Backend](https://github.com/bluearchive-cafe/Cafe.Launcher.Backend)、[Cafe.Launcher.Downloads](https://github.com/bluearchive-cafe/Cafe.Launcher.Downloads) |

</details>

## 许可与致谢

本项目源码基于 [MIT License](LICENSE) 开源，第三方依赖许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。感谢 Avalonia、CommunityToolkit.Mvvm、Material.Icons.Avalonia 等开源项目，以及所有参与测试、翻译与问题反馈的贡献者。
