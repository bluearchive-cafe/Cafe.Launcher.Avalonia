# 架构决策记录（ADR）

只记录难以撤回、从代码中看不出原因且存在实际取舍的决定。编号不重排、不复用。

- [ADR-0001：为何独立执行自更新、分别校验版本和文件](0001-standalone-native-aot-updater.md)
- [ADR-0002：为何分开保存启动器和游戏设置、统一写入](0002-storage.md)
- [ADR-0003：为何不可恢复崩溃仅由隔离进程报告](0003-isolated-crash-reporting.md)
- [ADR-0004：为何按所有权与进程家族识别游戏，且卸载默认删除整个目录](0004-game-process-identification-and-uninstall.md)
