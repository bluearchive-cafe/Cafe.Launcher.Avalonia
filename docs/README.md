# Cafe Launcher 工程文档

安装、使用和故障排查统一由[蔚蓝咖啡厅文档站](https://docs.bluearchive.cafe/cafe-launcher/)维护。预发布版的变更和升级注意事项见[发布说明](../CHANGELOG_RELEASE.md)。

## 开发与维护

- [本地开发与测试](dev/development.md)：环境、脚本、依赖和覆盖率。
- [架构设计](design/architecture.md)与[架构决策](design/adr/README.md)：项目分层、启动流程、自更新与设置持久化。
- [界面与 XAML](design/design-system.md)：主界面和崩溃窗口的资源边界。
- [本地化](dev/localization.md)与[领域术语](../GLOSSARY.md)：四语资源和容易混淆的概念。
- [打包与发版](dev/release.md)：分发格式、原生运行时、版本和发布流程。

## 仓库根目录文档

- [README.md](../README.md) / [README.en.md](../README.en.md)：项目概览（中 / 英）
- [CONTRIBUTING.md](../CONTRIBUTING.md)：参与贡献与 PR 规范
- [SECURITY.md](../SECURITY.md)：安全策略与私密漏洞上报
- [TERMS.md](../TERMS.md) / [PRIVACY.md](../PRIVACY.md)：用户协议与隐私政策（同时内嵌于首次启动向导）
- [LICENSE](../LICENSE) / [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md)：MIT 开源许可及第三方组件声明
- [AGENTS.md](../AGENTS.md)：面向 AI 编程助手的仓库速查规范（English）

## 维护文档时

- 界面或行为变化时，对照实际界面、脚本或测试，标出[文档站](https://github.com/bluearchive-cafe/docs)需同步的中英文页面和适用版本。核对 README、应用内帮助和 Issue 模板的链接，仓库内不另写使用指南。
- 变更工程规则时更新对应指南和测试；移动文件时核对链接、标题锚点和代码引用。领域术语只记录混淆后会影响行为判断的概念。
- 用户协议和隐私政策会嵌入应用。实质修订时更新对应文件的日期，将 `TERMS.md` 中的协议版本与 [LauncherAgreement.CurrentVersion](../src/Cafe.Launcher.Core/Constants/LauncherAgreement.cs) 同步，验证已有用户重新确认的流程。
