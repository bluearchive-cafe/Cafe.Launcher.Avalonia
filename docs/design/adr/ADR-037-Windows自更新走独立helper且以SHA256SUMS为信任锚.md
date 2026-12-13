# ADR-037：启动器自更新走独立 helper 或系统包管理器，以 SHA256SUMS 为信任锚

- 状态：✅ 已接受（2026-09-25 补齐可用性原因判定；2026-09-27 固定内部协议 v1；2026-11-29 扩展至 Linux AppImage 与系统包管理器）
- 日期：2026-09-23
- 相关：[ADR-027](ADR-027-策略判定结果与确认后拒绝反馈.md)、[ADR-047](ADR-047-改名跨版本的升级迁移由安装器清理旧可执行文件并启动新版本.md)

## 背景

应用内自更新需要跨越 Windows 文件锁、Inno Setup 提权/互斥量以及 Linux 发行包边界，且涉及本地二进制执行，必须建立失败闭合的完整性校验与回滚边界。

## 决策

1. **信任锚与失败闭合**：所有应用内更新包必须与同一 release 的 `SHA256SUMS` 核对 SHA-256；缺失校验值、缺失目标资产或校验不符一律中止并退化为「前往发布页」，绝不无校验执行。应用前在 helper 或终端内二次校验。
2. **类型化可用性判定**：下载前统一判定 `LauncherUpdateInAppAvailability`（平台不支持 / 本机缺少更新工具 / 该版本无可校验包），不压缩为裸布尔；不可用时直接说明原因并将主操作改为「前往发布页」。
3. **版本化内部协议 v1**：`Cafe.Launcher.Updater`（及 `Updater.Core`）为独立无第三方依赖的 Native AOT helper，仅接受主程序调用 `apply --protocol-version 1 ...`（由 `UpdaterArguments` 序列化与严格校验，`UpdaterExitCode` 固定退出码），不构成公开 CLI 承诺。
4. **Windows 应用路径**：
   - 安装版（存在 `.cafe-launcher-install`）下载 `_setup.exe`；helper 复制到 `%TEMP%` 运行，等主进程退出后以 `runas` 静默安装并显式重启新版本。
   - 便携版下载 `_win-x64.zip`；同卷暂存并校验含预期主程序后整目录换位，新版本启动成功前保留旧目录备份，失败则回滚并尝试重启旧版。
5. **Linux x64 应用路径（2026-11-29）**：
   - **AppImage**：随包携带独立 Native AOT helper，主进程退出后在同文件系统二次校验、备份旧镜像并原位替换重启，失败回滚；不提权。
   - **DEB / RPM / Arch**：凭 `/usr/bin/cafe-launcher` 包装器标记识别；在交互终端等待主进程退出、二次校验后由 `sudo` 调用固定路径 `apt-get` / `dnf` / `pacman`，不读取或保存密码，不以 root 重启。
   - **macOS 与 Linux `tar.gz`**：保留浏览器前往发布页手动更新。
6. **失败留痕**：helper 失败写入数据根下 `update-apply.log`，保留原可用版本。

## 备选方案与取舍

- **运行时生成 `.cmd`/`.ps1` 脚本或由旧主程序直接自替换**：脚本难测且易触发安全软件误报，运行中主程序受文件锁限制；独立 helper 边界清晰、可单元测试。
- **仅靠 HTTPS / GitHub 域名**：不校验包体内容完整性，同 release `SHA256SUMS` 成本低且失败闭合。

## 已知限制

- 当前发行包无代码签名，信任锚建立在 GitHub 发布账号、TLS 与 `SHA256SUMS` 之上（见 `CODEBASE_AUDIT.md` `AUD-PKG-002`）。
