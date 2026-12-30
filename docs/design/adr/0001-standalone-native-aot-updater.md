# ADR-0001：独立执行自更新，分别验证版本和文件

Windows 会锁定运行中的程序文件，Linux AppImage 替换后也可能无法重新打开原来的托管程序包。因此这两种更新交给[独立助手](../../../src/Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj)，等主进程退出后再执行。Release 用 Native AOT 让助手脱离待替换目录运行；代价是构建需要本机工具链，[更新内核](../../../src/Cafe.Launcher.Updater.Core/)必须保持无外部包依赖并支持裁剪。Linux 系统包由发行版包管理器安装，以保留安装记录和依赖关系。

旧安装包与旧校验清单彼此匹配，即使摘要校验通过，也可能与声明的版本不符。因此需要两次检查：

1. 下载前，[LauncherReleaseTrustValidator](../../../src/Cafe.Launcher.Core/Services/LauncherReleaseTrustValidator.cs) 核对声明版本、仓库下载前缀、标签和单段包名，丢弃不符合配置的镜像地址。
2. 安装前，助手通过 [PackageIntegrity](../../../src/Cafe.Launcher.Updater.Core/PackageIntegrity.cs) 复核实际安装包的 SHA-256；[Linux 系统包](../../../src/Cafe.Launcher.Core/Services/Update/LinuxPackageUpdate.cs)在暂存后用 `sha256sum` 复核。校验仍依赖发布源及同一版本 `SHA256SUMS` 的可信性。
