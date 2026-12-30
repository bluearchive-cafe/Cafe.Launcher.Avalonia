# ADR-0004：按所有权与进程家族识别游戏，卸载默认删除整个目录

## 为什么不只追踪启动 PID

游戏启动宿主可能先于主程序退出，反作弊组件可能独立运行，且受保护进程的镜像路径有时不可读；单靠启动 PID、子进程树或可执行文件路径都会漏判。因此 [GameProcessTracker](../../../src/Cafe.Launcher.Core/Services/GameRuntime/GameProcessTracker.cs) 按平台采用分层判据：

- **Windows**：从本地启动配置提取可执行文件名，以 `_` 为分段边界匹配同族进程名，跳过已退出或零线程僵尸进程；可读镜像路径时排除明确位于其他目录的同名进程（含重解析点/`subst`），路径受保护时回退至名字家族。
- **Linux**：`/proc/<pid>/comm` 仅保留 15 字节易发生截断，[LinuxProcessScanner](../../../src/Cafe.Launcher.Core/Services/GameRuntime/LinuxProcessScanner.cs) 与 [UnixGameProcessMatcher](../../../src/Cafe.Launcher.Core/Services/GameRuntime/UnixGameProcessMatcher.cs) 依次按启动器注入的 `CAFE_LAUNCHER_GAME_ID` 环境变量、安装目录文件映射、进程名字家族判定归属，确保启动器重启后仍能识别存活游戏。

预检与实际写入/删除之间可能存在时间差，因此在破坏性操作前须再次复查进程；确认游戏运行或扫描超时无法确认时直接拒绝操作，绝不自动强杀进程。会话看护以进程家族现身判定「运行中」，连续两轮成功扫描缺席才判定「已退出」。

## 为什么卸载默认删除整个游戏目录

游戏运行期自行下载的大部分资源不在启动器 `manifest.json` 内；仅按清单删文件会留下大量残留。因此 [GameUninstallService](../../../src/Cafe.Launcher.Core/Services/GameRuntime/GameUninstallService.cs) 默认删除整个游戏目录（含清单外文件），确认框须明确提示路径、体积与整树删除范围。

执行前先校验全部目标边界以防越界删除，对符号链接/重解析点仅删除链接本身不递归穿透；附加勾选仅控制启动器受管兼容目录，目录外的自定义 Prefix 始终保留，并在结果页如实区分已删除量、残留项与保留项。
