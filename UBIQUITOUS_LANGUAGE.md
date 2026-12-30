# 界面术语与翻译 / Ubiquitous Language

本表统一界面文案、发布说明与中英文用户文档中的核心概念及四语言译名。编写或修改用户可见文案时，先定位概念，再采用规范译名；服务端动态返回的文案保持原文。行为约束见 [CONTEXT.md](CONTEXT.md)，本地化资源键与校验命令见[开发规范 §6](PROJECT_CONVENTIONS.md#6-本地化)。

使用步骤：

1. 在「概念与定义」中确认准确概念并避开禁用别名。
2. 在「四语言规范译名」中选用对应语言的标准名称；未收录的内部实现名词不得出现在用户文案中。
3. 改动文案后按「翻译规则」与「保留词」自查，并运行 `pwsh ./dev.ps1 i18n` 与 `LocalizationTerminologyTests`。

## 概念与定义

### 启动器与游戏文件

| 概念 (English) | 定义 | 避免使用的别名 |
| --- | --- | --- |
| **Launcher** | Cafe Launcher 桌面应用程序本身。 | Client / 客户端 |
| **Game installation** | 已安装的 Blue Archive 游戏本体及其受跟踪的本地安装状态。 | Game files |
| **Manifest** | 用于校验、修复、更新或卸载游戏的文件清单与元数据。 | List, config |
| **Launch verification** | 启动游戏前按用户配置执行的文件完整性校验。 | Launch check, validation |
| **Repair** | 将本地游戏与所选文件清单逐项比对（CRC64）并恢复缺失或损坏文件的操作。 | Fix, recovery |

### 下载源与汉化资源

| 概念 (English) | 定义 | 避免使用的别名 |
| --- | --- | --- |
| **Download source** | 提供游戏清单与补丁文件的下载提供方。 | Download line, CDN line |
| **Official download source** | 官方启动器对应的下载提供方。 | Official line |
| **Cafe download source** | 蔚蓝咖啡厅（BlueArchive.Cafe）运营的下载提供方。 | Cafe line, Cafe CDN |
| **Resource Panel** | 按汉化 UID 管理游戏汉化资源开关的启动器面板。 | Resource Control Panel |
| **Chinese-localized resources** | 通过资源面板为指定 UID 配置的游戏文本、主线中配、图像视频三类汉化资源。 | Localized resources, translation files |
| **Localization UID** | 用于保存蔚蓝咖啡厅资源偏好的 8 位大写字母标识，不同于游戏内数字账号 UID。 | Account ID, numeric UID |
| **Resource preferences** | 存于蔚蓝咖啡厅服务端的汉化资源开关；勾选改动先留在草稿，保存后才提交。 | Local resource edits, local patch settings |
| **Local or private network address** | 解析到本机或局域网/内网的更新或下载目标，仅在高级「网络兼容」选项开启时放行。 | LAN address, loopback address |

### 启动器自更新

| 概念 (English) | 定义 | 避免使用的别名 |
| --- | --- | --- |
| **Update channel** | 启动器检查自身更新时跟随的发行轨道。 | Update frequency, channel setting |
| **Stable** | 仅接收无测试预发布标签版本的更新通道。 | Production build |
| **Beta** | 同时接收测试预发布版（`alpha`/`beta`/`rc`）的更新通道。 | Preview, nightly |
| **Launcher self-update** | Windows 与 Linux x64 匹配发行包、核验 `SHA256SUMS` 并在退出后由独立更新助手（Windows / AppImage）或交互终端系统包管理器（DEB / RPM / Arch）应用的更新流程。 | Auto update, in-app upgrade |
| **Restart to Update** | 将已校验安装包移交更新工具并退出当前启动器的操作。 | Update now, apply update |
| **View Update** | 打开更新说明对话框的操作。 | Show changelog |
| **Open Release Page** | 无法应用内更新时在浏览器打开 Releases 页面的兜底操作。 | Manual download |
| **In-app update unavailable** | 当前宿主无法自动应用更新的状态，必须向用户说明具体原因（不受支持的平台、缺少更新助手或系统包管理器/`sudo`/终端、或发布缺少可校验安装包），主操作为「前往发布页」。 | Not supported, download manually |

### 游戏任务

| 概念 (English) | 定义 | 避免使用的别名 |
| --- | --- | --- |
| **Operation panel** | 主窗口常驻操作区，展示当前游戏状态与下一步主操作。 | Install panel, progress panel |
| **Task dialog** | 用于选择并提交首次安装准备参数的模态对话框。 | Task center, task history |
| **Task progress card** | 主按钮上方的紧凑非模态悬浮卡片，展示阶段进度、已传输/总大小、速度、控制按钮与结果，不设展开明细。 | Task center, task history |
| **Task result** | 仅在当前启动器会话内保留的完成、停止或失败结果。 | History record |

### 外观、状态与通用术语

| 概念 (English) | 定义 | 避免使用的别名 |
| --- | --- | --- |
| **Status panel** | 主窗口底部可选状态区域，展示游戏会话、启动校验、网络、下载源与版本；选项为「不显示」与「简略」。 | Status bar / 状态栏 |
| **Motion** | 界面动态效果设置（跟随系统 / 完整动态效果 / 减少动态效果），统一控制界面动画、横幅自动轮播与视频背景播放。 | Animation setting, effects |
| **Close behavior** | 启动器自绘关闭按钮的动作（最小化到托盘 / 退出），不改写系统级关闭手势。 | Window close setting, exit setting |
| **After game launch** | 游戏启动成功后启动器的动作（保持窗口打开 / 最小化到托盘 / 退出启动器）。 | Launch completed action |
| **Game window mode** | 启动游戏时的窗口形态：跟随游戏设置（默认，不附加参数）、全屏（内存附加无边框全屏参数）、窗口化，以及仅 Windows 提供的最大化与最小化（通过 OS 窗口操作施加，不修改游戏文件或进程）。 | Window mode dropdown, borderless launch |
| **Follow game settings** | 默认游戏窗口模式，不附加任何窗口参数，保持游戏自身设置。 | Default window mode |
| **Windowed launch** | 窗口化模式，仅向启动命令追加 Unity 窗口化参数，不改动共享安装配置。 | Window mode, borderless launch |
| **Window size** | 窗口化启动时使用的宽高像素值。 | Resolution, display size |
| **Window size source** | 窗口化尺寸取自启动瞬间启动器客户区大小或用户自定义宽高。 | Resolution source |
| **Video background** | 替代静态壁纸渲染在界面底层循环播放的本地视频。 | Animated wallpaper |
| **Video background volume** | 持久化的视频音量（0–100，默认 0）。 | Media volume |
| **Mute video background** | 独立静音开关，开启后保留已调音量以便取消静音恢复。 | Disable audio |
| **Remote** | 通过网络获取的内容（如远程壁纸、公告）。 | Online |
| **Banner** | 首页轮播宣传图或新闻横幅，非游戏内「活动」。 | Event, activity / 活动 |
| **Fatal** | 致命错误日志级别，日志筛选与日志级别设置使用同一译名。 | Critical |
| **Game starting** | 已触发启动但尚未确认游戏进程家族现身的会话状态。 | Launching |
| **Game running** | 已确认游戏进程家族存活的会话状态。 | Playing |
| **Game exited** | 确认游戏进程家族退出的会话状态。 | Closed |
| **Terminate Game** | 由用户主动确认的强杀操作，依次结束受跟踪宿主与游戏进程家族。 | Kill game, force quit |
| **User Agreement and Privacy Policy** | 首次向导征询并在版本变更时重新提示的法律文档，以中文版本为准。 | Terms of service, EULA |

### 代理模式

| 模式 (English) | 定义 | 避免使用的别名 |
| --- | --- | --- |
| **Automatic system proxy** | 启动器默认网络模式，交由运行时自动采用系统代理。 | 跟随系统 |
| **Direct connection** | 显式绕过所有代理的直连模式。 | 直连、直接 |
| **System proxy (prefer manual settings)** | 优先使用操作系统手动配置的代理，无显式配置时回退自动检测。 | 已配置的系统代理、設定済みシステムプロキシ |

## 四语言规范译名

| English | 简体中文 | 繁體中文 | 日本語 |
| --- | --- | --- | --- |
| Launcher | 启动器 | 啟動器 | ランチャー |
| Contributors | 贡献者 | 貢獻者 | コントリビューター |
| Special Thanks | 特别感谢 | 特別感謝 | スペシャルサンクス |
| BlueArchive.Cafe | 蔚蓝咖啡厅 | 蔚藍咖啡廳 | BlueArchive.Cafe |
| Operation panel | 操作面板 | 操作面板 | 操作パネル |
| Task dialog | 任务对话框 | 工作對話框 | タスク画面 |
| Task progress card | 任务悬浮卡片 | 任務懸浮卡片 | タスク進捗カード |
| Hide | 收起 | 收起 | 閉じて続行 |
| View progress | 查看进度 | 查看進度 | 進捗を表示 |
| View result | 查看结果 | 查看結果 | 結果を表示 |
| Video background | 视频背景 | 影片背景 | 動画背景 |
| Video background volume | 视频背景音量 | 影片背景音量 | 動画背景の音量 |
| Mute video background | 视频背景静音 | 影片背景靜音 | 動画背景のミュート |
| Manifest | 文件清单 | 檔案清單 | マニフェスト |
| Launch verification | 启动校验 | 啟動校驗 | 起動チェック |
| Local manifest | 本地文件清单 | 本地檔案清單 | ローカルマニフェスト |
| Remote manifest | 远程文件清单 | 遠端檔案清單 | リモートマニフェスト |
| Off (launch verification) | 不校验 | 不校驗 | なし |
| Download source | 下载源 | 下載來源 | ダウンロードソース |
| Cafe download source | Cafe 下载源 | Cafe 下載來源 | Cafe ダウンロードソース |
| Official download source | 官方下载源 | 官方下載來源 | 公式ダウンロードソース |
| Official (option label) | 官方 | 官方 | 公式 |
| Cafe (option label) | Cafe | Cafe | Cafe |
| Remote | 远程 | 遠端 | リモート |
| Resource Panel | 资源面板 | 資源面板 | リソースパネル |
| Localization UID | 汉化 UID | 漢化 UID | 中国語化 UID |
| Chinese-localized resources | 汉化资源 | 中文化資源 | 中国語化リソース |
| Game text | 游戏文本 | 遊戲文字 | ゲームテキスト |
| Main story Chinese voice | 主线中配 | 主線中配 | メインストーリー中国語音声 |
| Images and videos | 图像视频 | 圖像影片 | 画像・動画 |
| Ready | 可用 | 可用 | 利用可能 |
| Maintenance pending | 待维护 | 待維護 | メンテナンス待ち |
| Banner | 横幅 | 橫幅 | バナー |
| Fatal | 致命 | 致命 | 致命的 |
| Update channel | 更新通道 | 更新頻道 | 更新チャンネル |
| Stable | 稳定版 | 穩定版 | 安定版 |
| Beta | 测试版 | 測試版 | ベータ版 |
| Restart to Update | 重启以更新 | 重啟以更新 | 再起動して更新 |
| View Update | 查看更新 | 查看更新 | 更新を見る |
| Open Release Page | 前往发布页 | 前往發布頁 | リリースページを開く |
| Game starting | 游戏启动中 | 遊戲啟動中 | ゲーム起動中 |
| Game running | 游戏运行中 | 遊戲執行中 | ゲーム実行中 |
| Game exited | 游戏已退出 | 遊戲已結束 | ゲームが終了しました |
| Terminate Game | 终止游戏 | 終止遊戲 | ゲームを終了 |
| User Agreement and Privacy Policy | 用户协议与隐私政策 | 使用者條款與隱私權政策 | 利用規約とプライバシーポリシー |
| Status panel | 状态面板 | 狀態面板 | ステータスパネル |
| Compact | 简略 | 簡略 | コンパクト |
| Motion | 动态效果 | 動態效果 | モーション |
| Follow system | 跟随系统 | 跟隨系統 | システム設定に従う |
| Full motion | 完整动态效果 | 完整動態效果 | フルモーション |
| Reduced motion | 减少动态效果 | 減少動態效果 | モーションを減らす |
| When closing window | 关闭窗口时 | 關閉視窗時 | ウィンドウを閉じるとき |
| After launching game | 启动游戏后 | 啟動遊戲後 | ゲーム起動後 |
| Follow game settings | 跟随游戏设置 | 跟隨遊戲設定 | ゲームの設定に従う |
| Windowed launch | 窗口化启动 | 視窗化啟動 | ウィンドウモードで起動 |
| Window size | 窗口尺寸 | 視窗尺寸 | ウィンドウサイズ |
| Game window mode | 游戏窗口模式 | 遊戲視窗模式 | ゲームウィンドウのモード |
| Fullscreen | 全屏 | 全螢幕 | フルスクリーン |
| Maximized | 最大化 | 最大化 | 最大化 |
| Windowed | 窗口化 | 視窗化 | ウィンドウモード |
| Minimized | 最小化 | 最小化 | 最小化 |
| Window size source | 窗口尺寸来源 | 視窗尺寸來源 | ウィンドウサイズの基準 |
| Follow launcher size | 跟随启动器大小 | 跟隨啟動器大小 | ランチャーのサイズに合わせる |
| Custom width and height | 自定义宽高 | 自訂寬高 | 幅と高さを指定 |
| Keep window open | 保持窗口打开 | 保持視窗開啟 | ウィンドウを開いたままにする |
| Minimize to tray | 最小化到托盘 | 最小化到系統匣 | トレイに最小化 |
| Exit | 退出 | 結束 | 終了 |
| Automatic system proxy | 自动检测系统代理 | 自動偵測系統代理 | システムプロキシを自動検出 |
| Direct connection | 直连（不使用代理） | 直連（不使用代理） | 直接接続（プロキシなし） |
| System proxy (prefer manual settings) | 系统代理（优先使用手动配置） | 系統代理（優先使用手動設定） | システムプロキシ（手動設定を優先） |
| Network compatibility | 网络兼容 | 網路相容性 | ネットワーク互換性 |
| Allow Local or Private Network Addresses | 允许本机或内网地址 | 允許本機或內網位址 | ローカルまたはプライベートネットワークのアドレスを許可 |
| Play time and task history | 游戏时长与任务记录 | 遊戲時數與工作紀錄 | プレイ時間と履歴 |
| Time breakdown | 时长明细 | 時數明細 | プレイ時間の内訳 |
| Launch game on success | 完成后启动游戏 | 完成後啟動遊戲 | 完了後にゲームを起動 |
| Network diagnostics | 网络诊断 | 網路診斷 | ネットワーク診断 |
| Portable preferences | 配置导入与导出 | 設定匯入與匯出 | 設定の移行 |
| Next wallpaper | 下一张壁纸 | 下一張桌布 | 次の壁紙 |

## 翻译规则

- 优先使用各语言自然译名，不机械在译名后追加英文原词。
- 首次说明或危险确认中可在「文件清单 / 檔案清單」后以括号注出 `Manifest`，短标签仅用本地化名称；日语直接用「マニフェスト」。
- 自动语言选项使用本地化 `languageAuto` 文案，不得硬拼英文 `(Auto)`。
- `banner` 统一译为「横幅 / 橫幅 / バナー」，不译为「活动」。
- 同一语言内日志筛选与日志级别设置使用相同的 **Fatal** 译名。
- 句子文案指称下载源时必须用全称（`Cafe 下载源` / `官方下载源` 等），选项标签、按钮与状态面板值才可用短名（`Cafe` / `官方`）；禁止简称为「Cafe 源」或「Cafe CDN」。
- 汉化资源必须明确「汉化」语义（简中「汉化资源」、繁中「中文化資源」、日语「中国語化リソース」、英文 `Chinese-localized resources`），禁止使用笼统的「本地化资源」。
- **Status panel** 统一指底部可选区域，不称为「状态栏 / 狀態列 / ステータスバー」。
- 面向用户的设置名为 **Motion**（「动态效果 / 動態效果 / モーション」），「动效」仅作内部设计术语；降低动画统一为「减少动态效果 / 減少動態效果 / モーションを減らす」，不用「无动画」。
- 严格区分 **关闭窗口时** 与 **启动游戏后** 的「退出」含义，后者须明确指明退出「启动器」。
- 普通界面文案禁止使用间隔号（`·`）拼接字段，改用自然标点或独立布局；专有名词与外部数据除外。

## 保留词与外部内容

- `UID`、`CDN`、`API`、`Cafe Launcher` 及所有文件名原样保留，不翻译、不改大小写。
- 服务端动态返回的公告、新闻与更新说明保留原文，本表仅约束启动器自有界面文案。

## 概念关系

- 一个**游戏安装**对应一份本地**文件清单**；所选**下载源**提供远端文件清单与补丁文件。
- **启动校验**在启动前核验文件存在与大小；**修复**按所选下载源的清单执行 CRC64 还原。
- 选择 **Cafe 下载源** 时，**资源面板**用于管理**汉化资源**；UID 配置存于本地，资源偏好存于蔚蓝咖啡厅服务端，不直接改写本地游戏文件。
- **更新通道**决定可接收的版本轨道（稳定通道「稳定版」与下载徽章「正式版」同指正式发布轨）；**启动器自更新**仅在通过 `SHA256SUMS` 校验后应用，否则进入**无法应用内更新**并引导**前往发布页**。
- **状态面板**整合展示游戏会话状态、启动校验、网络、下载源与版本；游戏**会话状态**与**启动校验**彼此独立。
