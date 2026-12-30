# ADR-0002：分开保存启动器和游戏设置，统一写入

启动器在创建主窗口前就要访问单实例信号和日志。为避免初始化、业务服务与测试各自计算出不同路径，只有组合根及[隔离测试](../../../tests/Cafe.Launcher.Tests/TestUserDataIsolationTests.cs)列出的初始化代码可以解析进程数据目录。其他模块接收注入的 [LauncherDataRoot](../../../src/Cafe.Launcher.Core/Services/LauncherDataRoot.cs)。

## 为什么拆分文件

界面、网络等全局偏好保存在 `settings.json`，游戏安装路径、下载源、汉化 UID 与兼容环境保存在 `games/<gameId>/settings.json`。两份文件可分别恢复；游戏安装目录中的清单和配置仍遵循游戏提供方的格式。[便携偏好](../../../src/Cafe.Launcher.Core/Models/PortablePreferences.cs)只导出可迁移字段，导入后先进入草稿，用户保存后才写盘。

两份[设置文档](../../../src/Cafe.Launcher.Core/Models/SettingsStorageDocuments.cs)都要求顶层对象和受支持的整数 `schemaVersion`（当前为 `1`）。v2 预发布版不自动迁移旧路径或字段。[读取服务](../../../src/Cafe.Launcher.Core/Services/LauncherSettingsService.cs)区分两类故障：

- 结构损坏或版本无效：尝试将对应文件备份为同目录的 `settings.json.bak`，仅该文件负责的设置回退到默认值。单字段异常时尽量保留其他有效值。
- 临时不可读：保留最近可靠快照；首次读取还没有可靠快照时，禁止用临时默认值覆盖原文件。

## 为什么统一写入

设置页、窗口和资源面板都能修改设置。为避免旧快照覆盖其他入口刚保存的值，生产代码通过 `ILauncherSettingsService` 读取，统一由 [ISavedSettingsWriter](../../../src/Cafe.Launcher.Core/Services/SavedSettingsWriter.cs) 串行提交。局部变更用 `UpdateAsync`，整份替换用 `ReplaceAsync`。依赖旧值的变更在事务内派生，写入成功并通知观察者后才放行下一次写入。

两份设置可以分别恢复，但写入要协调两个文件。每份文件单独原子替换；第二份写入失败时尝试回滚第一份。进程意外终止仍可能造成两份文件版本不同。

修改存储格式时，同时核对[读写与恢复测试](../../../tests/Cafe.Launcher.Tests/LauncherSettingsServiceTests.cs)、[设置写入约束](../../../tests/Cafe.Launcher.Tests/SettingsWriteOwnershipTests.cs)和[设置复制及比较测试](../../../tests/Cafe.Launcher.Tests/LauncherSettingsTests.cs)，在发布说明中写明兼容范围与用户需要的操作。
