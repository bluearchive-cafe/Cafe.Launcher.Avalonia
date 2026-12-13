# ADR-063: Core 持有已保存设置快照与可选落盘观察者

- **状态**：已接受（修订 [ADR-024](ADR-024-已保存设置唯一写入方.md) 的反向接缝，关闭 `AUD-ARCH-017`）
- **日期**：2026-12-13

## 背景

ADR-024 确立了 `ISavedSettingsWriter` 为 `settings.json` 的唯一写入方，ADR-028 确立了 HTTP/2、代理模式与私网放行开关按使用时机拉取已保存设置。此前 Core 没有维护已保存设置的内存快照，而是通过 `ISettingsDraftOwner` 反向读取表现层 `SettingsEditor` 的快照，并暴露了表现层概念 `SaveDraftAsync()`：

1. 在无表现层的 Core-only 容器中，网络偏好闭包静默回退到 `CreateDefaults()`，忽略真实 `settings.json`（`AUD-ARCH-017`）；
2. `SavedSettingsWriter` 强制要求注入非空 `ISettingsDraftOwner`，导致 Core-only 容器无法解析 `ISavedSettingsWriter`；
3. Core 契约混入了表现层专属概念「设置草稿」（与 [UBIQUITOUS_LANGUAGE.md](../../../UBIQUITOUS_LANGUAGE.md) 中 `已保存设置` / `设置草稿` 的区分相冲突）。

## 决策

1. **Core 持有权威已保存快照**：`LauncherSettingsService` 在内存缓存当前已保存设置快照；每次 `ReadAsync` 与 `SaveAsync` 同步刷新缓存；冷启动首次访问 `GetSavedSnapshot()` 且尚未加载过时，从 `settings.json` 惰性水合一次（文件缺失或不可读时回退默认值）。
2. **组合根偏好闭包直读 Core 快照**：`LauncherCoreServiceCollectionExtensions` 中的 HTTP/2、代理模式和 URL 校验偏好闭包直接读取 `LauncherSettingsService.GetSavedSnapshot()`，保持 ADR-028 的按需拉取语义。
3. **以可选的 `ISavedSettingsObserver` 取代 `ISettingsDraftOwner`**：
   - 从 `ISavedSettingsWriter` 移除 `SaveDraftAsync()`；设置页保存改为在事务锁内调用 `ReplaceAsync(_ => editor.GetSnapshot())`；
   - `SavedSettingsWriter` 接受 `IEnumerable<ISavedSettingsObserver>?`（可为空），在落盘提交后于同一事务锁内以 `CancellationToken.None` 依次等待各观察者完成同步；
   - 表现层的 `SettingsEditor` 实现 `ISavedSettingsObserver`，仍把收口调度到 Avalonia UI 线程，完整保留 ADR-024 的串行化与“写入返回即编辑器已同步”契约。

## 权衡与后果

- **优点**：彻底消除 Core 对表现层的逆向依赖，Core-only 宿主零额外注册即可正确读写 `settings.json` 与网络偏好；领域边界与词汇表一致。
- **代价**：`LauncherSettingsService.GetSavedSnapshot()` 在冷启动且未调用过 `ReadAsync()` 的极少数路径下会执行一次同步文件读取（常规 UI 启动中 `ReadAsync()` 仍先执行并填充缓存）。
