# Cafe Launcher Linux P0-A 实机验证记录（2026-09-22）

> 记录日期：**2026-09-22** · 基准提交：`f4b57fb`（Debug 构建，`1.1.0-beta.10`）
>
> 证据来源：当时实机 `~/.local/share/Cafe Launcher/unified.log`、`prefix_metadata.json`、`compatibility_environment.json` 与运行期 `/proc` 快照。本文件为历史实机归档，不随现行代码改写。

## 验证摘要

```yaml
verified_at: 2026-09-22T23:45:26+08:00
verifier: 项目维护者（整理自日志与 /proc 快照）
result: pass
steps:
  first_launch: pass   # 23:42:46 GameLaunch（含 Prefix 初始化）
  login: pass
  in_game: pass
  normal_exit: pass    # 由 23:44:29 第二次启动推得
  relaunch: pass       # 23:44:29 GameLaunch
environment:
  distro: Arch Linux
  session: unknown     # 当时未采集 system-info
  gpu: unknown
  gpu_driver: unknown
  vulkan: unknown
runner:
  umu_version: 1.4.4
  proton_build: /home/gytxtx/.local/share/Steam/compatibilitytools.d/UMU-Proton-10.0-4
  wine_version: unknown
  dxvk_version: unknown
  game_id: blue-archive-jp
anti_cheat:
  present: true
  version: unknown
  behavior: loads and passes   # XignCode (xxd-0.xem) 运行，成功进入游戏内
client:
  game_version: 1.72.0
  launcher_version: 1.1.0-beta.10 (f4b57fb, Debug)
notes: 单组合实机（UMU 1.4.4 + UMU-Proton-10.0-4 + NTFS3 游戏目录，Debug 构建）
```

## 关键取证

- **两次启动**：`unified.log` 于 23:42:46 与 23:44:29 均记录 `[GameLaunch] 游戏进程已启动`（`Runner: umu / RunnerVersion: 1.4.4 / Proton: auto`）。
- **前缀复用**：`prefix_metadata.json` 记录 `launchCount: 2`、`createdAt 23:42:46`、`lastLaunchedAt 23:44:29`，同一前缀创建信息保留且计数累加。
- **环境预检**：`compatibility_environment.json` 记录 `distribution: Arch Linux`、`caseSensitive: true`、`findings: []`。
- **反作弊**：`xxd-0.xem`（XignCode）独立存活，游戏顺利进入主界面未被拦截。
- **所有权标记透传（[ADR-036](../adr/ADR-036-Linux游戏进程按启动器所有权标记识别.md) 核心依据）**：启动器退出（23:45:26 `Session ended`）后游戏仍运行，读取 `/proc/<pid>/environ` 确认 `CAFE_LAUNCHER_GAME_ID=blue-archive-jp` 稳定出现在 `umu.exe`、`BlueArchive.exe` 与 `xxd-0.xem` 上，且 `PROTONPATH` 指向 `UMU-Proton-10.0-4`，证实标记可穿透 UMU / pressure-vessel 且在启动器重启后仍可识别。

## 结论与边界

- 该单组合完成首启（含前缀初始化）、登录、进游戏、退出与二次启动全流程，XignCode 未拦截。
- 证据仅覆盖 **Arch Linux + UMU 1.4.4 + UMU-Proton-10.0-4 + NTFS3 + Debug 构建**，不保证其他发行版、运行器、Proton 版本、GPU 驱动或后续游戏版本同样可用。
- 本次未采集桌面会话与图形信息；后续提交 `8486b80` 新增的 `/proc/<pid>/maps` 归属与 `runningProtonBuild` 读取仅经单元测试验证，未在该次实机复测。
