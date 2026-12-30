# libmpv 视频背景研究与复测记录

> 记录日期：2026-10-31（2026-11-01 补充生命周期对照；2026-11-10 补充逐帧保留定位；2026-12-13 下线实验原型，仅保留生产播放器专项复测）。
>
> 生产实现已正式合入设置与 Release：行为契约见[领域契约「背景与视频」](../../CONTEXT.md#背景与视频)，运行库获取与复测命令见[开发指南「视频背景运行库与专项验证」](../DEVELOPMENT.md#视频背景运行库与专项验证)。

## 复测要求

- 执行命令见[开发指南](../DEVELOPMENT.md#视频背景运行库与专项验证)。默认使用随包固定的 LGPL DLL，脚本会核对生产副本与目标 DLL 的 SHA-256。
- 至少执行 6 轮，以确保丢弃热身后仍保留两个互不重叠的采样窗口。
- 完整通过要求：内存增长未超门槛、每轮释放后播放器/渲染器/参数 arena 计数均归零、进程正常退出且具备有效 GPU 计数器（缺少 GPU 计数器不判通过）。
- `-ContinueAfterMemoryFailure` 仅用于在超限时继续采集后续数据，最终退出码仍为失败。可用 `-VideoPath` 指定实测片段，或通过 `-HeapDumpToolPath` 在第 2 轮与末轮采集托管堆快照。

## 2026 年原型实验参数（已移除）

历史原型阶段提供 `Production`、`Video`、`Blank`、`Pattern`、`Finish`、`ReuseSurface` 测量模式及 `-SteadyPaused`、`-RecycleSeconds` 参数，以及仅用于隔离实验的环境变量（`CAFE_VIDEO_PROTOTYPE_HWDEC`、`CAFE_VIDEO_PROTOTYPE_MPV_OPTIONS`、`CAFE_VIDEO_PROTOTYPE_GLFINISH_FRAMES`、`CAFE_VIDEO_PROTOTYPE_CONTINUOUS_REDRAW`、`CAFE_VIDEO_PROTOTYPE_SKIP_DRAW`），均已随原型移除，不进入生产路径。

## 2026-11-01 生命周期对照

使用当时随包 LGPL DLL（SHA-256 `91f6d66c21dbe19189a085055d393f8839048467fd314460908a9642a58ba7cb`）、1080p30 测试视频与 Windows 默认合成。丢弃前两轮热身后，对比热身后前两轮与末两轮均值（1 MB = 1024² bytes；仅反映样本窗口，不能外推所有显卡或长时上界）：

| 模式 | 轮数 | 释放后私有内存增长 | 释放后 GPU 专用内存增长 | 结论 |
| --- | --- | --- | --- | --- |
| 旧 GL 分离/重建（`Video`） | 12 | -21.55 MB | 96.879 MB | GPU 门槛失败 |
| 无 libmpv 空绘制（`Blank`） | 8 | -5.5 MB | 46.5 MB | GPU 门槛失败 |
| 分离前同步 GPU（`Finish`） | 8 | 17.4 MB | 43.123 MB | GPU 门槛失败 |
| 生产控件复用承载面（`Production`） | 12 | 30.5 MB | 0.195 MB | 循环通过，随后 60 秒播放正常退出 |
| 真实设置保存/放弃（`Production + ExerciseSettings`） | 8 | 64.65 MB | 0.088 MB | 私有内存门槛失败 |
| 同路径附加 `.gcdump` 堆快照 | 8 | -7.65 MB | 0.082 MB | 门槛通过（快照触发 GC，限制可比性） |
| 同路径无堆快照复测 | 12 | 54.0 MB | 1.088 MB | 私有内存门槛再次失败 |

**阶段结论**：
- 前三组对照表明 GPU 专用内存增长不依赖 libmpv 存活且 `glFinish` 无法消除。生产控件改为**每窗口复用单一 GL 承载面**（切回静态背景时仅在当前 GL 上释放 libmpv、清屏并停帧，窗口关闭时才分离承载面），使释放后 GPU 增长斜率降至 ~0.1–1.1 MB（代价是保留窗口级 GL 资源与驱动缓存，全进程释放后 GPU 读数约 184–199 MB）。
- 60 秒稳态播放约 30 fps、解码丢帧 0；每轮及最终释放后托管/原生资源计数全部归零，进程以 0 退出。
- `.gcdump`（第 2/8 轮：51.28 MB → 46.25 MB，对象数 388,017 → 366,120）未见托管堆净增长，但采集本身触发 GC 且 `dotnet-gcdump` 10.0.750501 在 .NET 10 下不保证无损缓冲，不作为零泄漏证明。窗口像素截图超时，Headless 仅覆盖承载面复用与状态切换。

## 2026-11-10 逐帧保留定位

使用 Steam 创意工坊实测片段（`maid_midori_2560_1600_short.mp4`，H.264、1920×1080、60 fps、约 8 秒循环），Avalonia 12.1.6、窗口 1300×754、100% 缩放，GL 栈为 `ANGLE (NVIDIA GeForce GTX 1050 Ti … Direct3D11)`（ANGLE 2.1.1，驱动 32.0.15.8157）。修复两处应用侧重复分配后，仍存在稳定私有内存上升斜率，对照结果如下：

| 实验条件 | 持续窗口 | 私有内存变化 | 增长速率 |
| --- | --- | --- | --- |
| 基线：连续播放（`d3d11va-copy`） | 123.5 s | 630.4 → 737.3 MB（+106.9） | 0.87 MB/s |
| 每帧 `glFinish` | 124.0 s | 626.0 → 730.5 MB（+104.5） | 0.84 MB/s |
| 软件解码（`hwdec=no`） | 123.6 s | 586.9 → 701.7 MB（+114.8） | 0.93 MB/s |
| `hwdec=d3d11va`（回落 `no`） | 64.0 s | 581.3 → 654.5 MB（+73.2） | 1.14 MB/s |
| `opengl-pbo=yes` | 63.9 s | 632.1 → 695.4 MB（+63.3） | 0.99 MB/s |
| `gpu-dumb-mode=yes` | 63.8 s | 521.1 → 549.9 MB（+28.8） | 0.45 MB/s |
| 暂停后每帧重绘同一帧（60 fps） | 124.0 s | 636.0 → 666.3 MB（+30.3） | 0.24 MB/s |
| 无 libmpv 变化像素（`Pattern`，60 fps） | 123.9 s | 265.2 → 270.1 MB（+4.9） | 0.04 MB/s |
| 7 分钟连续播放 | 430.7 s | 520.9 → 874.5 MB（+353.6） | 0.82 MB/s |
| 640×360、30 fps 片段 | 123.7 s | 419.0 → 495.4 MB（+76.4） | 0.62 MB/s |

**定位结论与边界**：
- 增长与 `mpv_render_context_render` 实际执行的 GL pass 数同量级（暂停重绘 ~4 KB/帧、`gpu-dumb-mode` ~7.5 KB/帧、默认管线 ~15–16 KB/帧），与解码方式、PBO 上传或 `glFinish` 无关；无 libmpv 的 `Pattern` 60 fps 基本持平，排除 Avalonia 合成器为主要来源。
- 7 分钟连续播放未见平台期（持续 ~0.82 MB/s）；释放播放器可归还部分内存，但 16 轮释放/重建仍有跨释放累积（+34.35 MB），生命周期回收不能构成上界；单独重建 render context 会导致帧率归零，不可作缓解手段。
- 本证据仅覆盖单机单卡（GTX 1050 Ti + ANGLE 2.1.1），未做 ETW / D3D11 分配栈追踪。

**处置结论（2026-11-10）**：接受该上游风险并登记为[审计台账 `AUD-PERF-009`](../../CODEBASE_AUDIT.md#已接受风险)；产品侧启用**窗口失焦暂停**（与隐藏/最小化并列），将逐帧累积限定在实际前台观看时长（真机冒烟确认失焦即 `IsActive=false`、`PlaybackPaused=true`、帧率归零，激活后原位恢复 59–60 fps）。32 MB 门槛保留用于短窗口释放/重建回归，不作为长时内存有界证明。

## 参考资料

- [mpv 嵌入与 Render API](https://github.com/mpv-player/mpv-examples/blob/master/libmpv/README.md)
- [mpv `render.h`：线程与资源约束](https://github.com/mpv-player/mpv/blob/master/include/mpv/render.h)
- [mpv `render_gl.h`：FBO 与 GL 初始化参数](https://github.com/mpv-player/mpv/blob/master/include/mpv/render_gl.h)
- [Avalonia `OpenGlControlBase`](https://docs.avaloniaui.net/api/avalonia/opengl/controls/openglcontrolbase)
- [Microsoft `dotnet-gcdump` 文档](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/dotnet-gcdump)
