# 多语言本地化指南

Cafe Launcher 提供四种界面语言。生成脚本会比对资源键、空值和占位符，翻译时还需核对同一概念在各个界面中的用词。

## 1. 资源文件位置与语言映射

所有 `.resx` 文件均位于 `src/Cafe.Launcher.UI/Resources/`：

| 文件 | 语言 | 说明 |
| --- | --- | --- |
| `LauncherStrings.resx` | English（中性基准） | 键集合与复合格式占位符的基准目录 |
| `LauncherStrings.zh-Hans.resx` | 简体中文 | 与基准键集合严格 1:1 对齐 |
| `LauncherStrings.zh-Hant.resx` | 繁體中文 | 与基准键集合严格 1:1 对齐 |
| `LauncherStrings.ja.resx` | 日本語 | 与基准键集合严格 1:1 对齐 |

## 2. 新增或修改文案的标准流程

1. **同步更新全部 4 个 `.resx` 文件**：
   - 新增键时，4 个文件必须同时添加相同键名，且值不能为空白。
   - 含 `{0}`、`{1}` 等复合格式占位符的文案，4 种语言的占位符索引集合必须完全一致，且符合 .NET 复合格式语法。
2. **重新生成本地化目录并校验契约**：
   ```powershell
   pwsh ./dev.ps1 i18n
   ```
   该命令依次运行：
   - [Generate-LocalizationCatalog.ps1](../../scripts/Generate-LocalizationCatalog.ps1)：校验 4 套 `.resx` 的键集合与占位符一致性，并更新强类型常量与本地化目录代码。
   - [Test-LocalizationContract.ps1](../../scripts/Test-LocalizationContract.ps1)：扫描生产 C# 源码，阻断绕过强类型键的裸字符串调用。
3. **在代码与 XAML 中引用**：
   - **C# 代码**：必须通过 `Constants/LocalizationKeys` 引用键名；禁止向 `T("...")`、`F("...")` 或 `I18n["..."]` 传入裸字符串字面量。
   - **XAML 视图**：沿用所在视图的 `I18n` 索引器绑定，例如 `{Binding Shell.I18n[downloadSource]}`，方括号中使用 `.resx` 键名。

> [!TIP]
> 修改 `.resx` 后，也可在 `dotnet build` 时传入 `-p:UpdateLocalizationCatalog=true` 刷新生成文件。常规构建使用 `-Check` 只读检查，连注释差异也会导致失败。需要调整生成代码的注释时，请修改生成脚本中的模板并重新生成。

## 3. CI 与构建期门禁

- **文本检查**：`.github/workflows/build.yml` 与 `verify.ps1` 在还原依赖前运行 `Test-LocalizationContract.ps1`。
- **编译期只读校验**：`Cafe.Launcher.UI.csproj` 的 `ValidateLocalizationCatalog` MSBuild Target 在每次编译前以 `-Check` 模式运行生成器（容器构建无 `pwsh` 时可通过 `-p:SkipLocalizationCatalogValidation=true` 显式跳过）。
- **运行时资源契约测试**：`verify.ps1` 与 CI 会在 Release 配置下运行 `*ResxResourceContractTests`，检查编译后的卫星程序集和嵌入资源能否正常解析。

- **术语核对**：译名以[四语资源](../../src/Cafe.Launcher.UI/Resources/)为准，改名时核对[领域术语](../../GLOSSARY.md)和[术语测试](../../tests/Cafe.Launcher.Tests/LocalizationTerminologyTests.cs)。翻译时注意：
  - 汉化资源须保留「汉化」语义（简中「汉化资源」、繁中「中文化資源」、日语「中国語化リソース」、英文 `Chinese-localized resources`），避免笼统译为「本地化资源」；
  - 句子文案指称下载源使用全称（如 `Cafe 下载源`、`官方下载源`），短名仅用于选项标签与状态值；
  - 区分「关闭窗口时：退出」与「启动游戏后：退出启动器」；
  - 普通界面文案避免使用间隔号拼接字段，改用自然标点或独立布局。
