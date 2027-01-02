<div align="center">

# Cafe Launcher

<img src="docs/assets/key-visual.png" alt="Cafe Launcher Key Visual" width="100%" />

[![星标](https://img.shields.io/github/stars/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&label=%E6%98%9F%E6%A0%87&color=efb700&logo=github)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia)
[![下载量](https://img.shields.io/github/downloads/bluearchive-cafe/Cafe.Launcher.Avalonia/total?style=flat-square&label=%E4%B8%8B%E8%BD%BD%E9%87%8F&color=0969da&logo=github)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases)
[![正式版](https://img.shields.io/github/v/release/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&color=3fb950&label=%E6%AD%A3%E5%BC%8F%E7%89%88)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/latest)
[![预发布版](https://img.shields.io/github/v/release/bluearchive-cafe/Cafe.Launcher.Avalonia?include_prereleases&style=flat-square&color=f0883e&label=%E9%A2%84%E5%8F%91%E5%B8%83%E7%89%88)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases)<br/>
[![构建](https://img.shields.io/github/actions/workflow/status/bluearchive-cafe/Cafe.Launcher.Avalonia/build.yml?style=flat-square&label=%E6%9E%84%E5%BB%BA)](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/actions/workflows/build.yml)
![Avalonia 12](https://img.shields.io/badge/Avalonia-12-8B5CF6?style=flat-square)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square)
[![许可证](https://img.shields.io/github/license/bluearchive-cafe/Cafe.Launcher.Avalonia?style=flat-square&label=%E8%AE%B8%E5%8F%AF%E8%AF%81&color=2ea043)](LICENSE)
[![支持平台](https://img.shields.io/badge/%E5%B9%B3%E5%8F%B0-Windows%20%7C%20Linux-2E7DF6?style=flat-square)](#下载与使用文档)

**Blue Archive 日服的开源社区桌面启动器**

基于 .NET 10 与 Avalonia 12 构建，采用 Material 3 界面设计。<br/>
既可直接复用官方启动器已有的游戏目录，也可全新安装；更新、校验修复、启动、汉化资源管理与外观定制，均可在同一个窗口内完成。

**[下载发行包](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases)** | [使用文档](https://docs.bluearchive.cafe/cafe-launcher/) | [常见问题](https://docs.bluearchive.cafe/cafe-launcher/faq) | [反馈问题](https://docs.bluearchive.cafe/cafe-launcher/feedback)

**简体中文** | [English](README.en.md)

</div>

> [!IMPORTANT]
> 本项目由社区独立维护，与 Nexon、Nexon Games、Yostar 及《Blue Archive》官方无隶属或合作关系。使用前请阅读[用户协议](TERMS.md)与[隐私政策](PRIVACY.md)。

> [!NOTE]
> `main` 分支已作为 v2 新起点重新初始化。<br/>
> 原 Yostar 发行时期的 v1 完整代码与历史提交已归档至 [`legacy/v1`](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/tree/legacy/v1) 分支。

---

## 核心特性

- **游戏管理**：既可复用官方启动器已有的游戏目录，也可全新安装。支持增量更新、CRC64 校验与修复、启动游戏以及创建快捷方式。
- **迁移游戏目录**：在设置的游戏页选择目标父目录，核对路径和空间后点击“复制并切换”。启动器校验安装清单文件、安装记录和 StreamingAssets 资源，成功保存并切换路径后，默认再次核对新旧文件并删除旧盘中一致的副本。取消勾选可保留原目录。无法安全清理的文件会列出，已切换的路径不受影响。其他自定义文件与兼容环境留在原处。
- **下载与网络**：支持官方下载源与 Cafe 下载源，可暂停、继续和限速；下载前检查可用空间，支持系统代理和直连。
- **汉化资源**：选择 Cafe 下载源后，可在「资源面板」中管理游戏文本、主线中配以及图像视频，并通过八位大写字母组成的汉化 UID 关联偏好。
- **外观与语言**：支持 Material 3 动态配色、浅色与深色主题以及图片或视频背景；界面支持简体中文、繁體中文、English 和日本語。
- **游玩记录与诊断**：可在本机查看游玩时长与最近任务；崩溃报告和日志仅保存在本机，由你决定是否导出和分享。

## 下载与使用文档

[下载发行包](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases) | [使用文档](https://docs.bluearchive.cafe/cafe-launcher/) | [安装与首次使用](https://docs.bluearchive.cafe/cafe-launcher/installation) | [常见问题](https://docs.bluearchive.cafe/cafe-launcher/faq)

v2 面向 Windows 10 1809 及以上版本（x64）和 Linux x64。在线文档以正式版为主，试用 v2 前请先阅读[预发布说明](CHANGELOG_RELEASE.md)，了解数据目录变更和备份要求。

## 开发与贡献

[工程文档](docs/README.md) | [贡献指南](CONTRIBUTING.md) | [安全策略](SECURITY.md) | [用户协议](TERMS.md) | [隐私政策](PRIVACY.md)

### 从源码构建

安装 [global.json](global.json) 指定的 .NET SDK 与 PowerShell 7（`pwsh`）。运行完整验证还需要[本机 Native AOT 工具链](docs/dev/development.md#1-环境准备)。

```powershell
# 构建主程序和更新助手，然后启动主程序
pwsh ./build.ps1 -IncludeUpdater
dotnet run --project ./src/Cafe.Launcher/Cafe.Launcher.csproj --no-build

# 运行单元测试与 Avalonia 无头界面测试
pwsh ./test.ps1

# 提交前完整验证（本地化契约、覆盖率棘轮、Release 构建与更新助手发布冒烟）
pwsh ./verify.ps1
```

更多开发脚本（`dev.ps1`、`coverage.ps1`）及 NuGet 锁文件规范请查阅 [本地开发与测试指南](docs/dev/development.md)。

## 反馈与社区

- **Bug 反馈与功能建议**：请前往 [GitHub Issues](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/issues) 并按模板提交。
- **使用交流与讨论**：欢迎在 [GitHub Discussions](https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/discussions) 发起讨论。
- **安全漏洞上报**：请遵循 [SECURITY.md](SECURITY.md) 发送邮件至 [feedback@bluearchive.cafe](mailto:feedback@bluearchive.cafe) 私密提交。

## 致谢

感谢在 v1 时期参与开发、测试与反馈的所有社区贡献者（包括但不限于 MF-Dust、Steve16234 及所有提交 Issue 与建议的玩家）。

默认壁纸[《初めてのゲーム》](https://www.pixiv.net/artworks/142932674)由めるき（Meruki）创作，12 月 8 日的[生日贺图](https://www.bilibili.com/opus/1279448041433071621)由与星bot创作。两幅作品的版权归各自作者所有，未纳入本项目的软件许可。

## 免责声明

本项目为社区维护的非官方桌面启动器，与 NEXON、NEXON Games、Yostar 或《蔚蓝档案 / Blue Archive》官方无任何隶属、背书或合作关系。本项目仅提供客户端下载管理与启动辅助功能，不包含亦不支持任何游戏内存修改、进程注入或绕过反作弊机制的行为。

## 许可证

- 本项目源代码采用 [MIT License](LICENSE) 开源。配套社区在线服务的使用规则见[用户协议](TERMS.md)。
- 随分发包附带的第三方组件及 `libmpv` 原生视频运行时遵循其各自许可证，详见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) 与 [native/libmpv/NOTICE.md](native/libmpv/NOTICE.md)。
