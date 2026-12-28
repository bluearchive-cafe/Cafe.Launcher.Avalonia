# 界面术语与翻译 / Ubiquitous Language

本表统一界面、发布说明和中英文用户文档中的概念与译名。先确定所指概念，再使用对应语言的规范名称；动态服务器文案保留原文。领域行为与状态约束见 [CONTEXT.md](CONTEXT.md)，资源键与生成命令见[开发规范 §6](PROJECT_CONVENTIONS.md#6-本地化)。

使用方法：

1. 在「概念与定义」中确认所指概念，并避开列出的别名。
2. 在「规范译名」中取对应语言的名称；未列出的内部概念不是用户可见术语。
3. 改写文案后按「翻译规则」与「保留词」自查。

## 概念与定义

### 启动器与游戏文件

| Term | Definition | Aliases to avoid |
| --- | --- | --- |
| **Launcher** | The Cafe Launcher desktop application. | Client |
| **Game installation** | The installed Blue Archive game and its tracked local state. | Game files |
| **Manifest** | The file list and metadata used to validate, repair, update, or uninstall a game installation. | List, config |
| **Launch verification** | The pre-launch integrity check configured by the user. | Launch check, validation |
| **Repair** | The operation that compares the game installation with a manifest and restores missing or damaged files. | Fix, recovery |

### Downloads and localized resources

| Term | Definition | Aliases to avoid |
| --- | --- | --- |
| **Download source** | The selected provider of game patch files and manifests. | Download line, CDN line |
| **Official download source** | The download source operated for the official launcher. | Official line |
| **Cafe download source** | The download source operated by BlueArchive.Cafe. | Cafe line |
| **Resource Panel** | The launcher interface for managing localized game resources for a UID. | Resource Control Panel |
| **Chinese-localized resources** | Game text, main-story Chinese voice, and image/video resources selected for a UID through the Resource Panel. | Localized resources, translation files |
| **Localization UID** | The eight-uppercase-letter identifier used for Cafe resource preferences. It is distinct from the numeric in-game account UID. | Account ID, numeric UID |
| **Resource preferences** | The resource selections stored on the Cafe service for a localization UID; checkbox changes remain pending until saved. | Local resource edits, local patch settings |
| **Local or private network address** | An update or download target that resolves to the user's computer or local network; accepted only while the advanced network-compatibility option is on. | LAN address, loopback address |

### Launcher updates

| Term | Definition | Aliases to avoid |
| --- | --- | --- |
| **Update channel** | The release track the launcher follows when checking for its own updates. | Update frequency, channel setting |
| **Stable** | The update channel that follows releases published without a prerelease tag. | Production build |
| **Beta** | The update channel that also follows prerelease builds. | Preview, nightly |
| **Launcher self-update** | The Windows and Linux x64 flow that downloads the matching release package, verifies it against the release `SHA256SUMS`, and applies it after the launcher exits via an independent updater helper (Windows and Linux AppImage) or the system package manager in an interactive terminal (Linux DEB, RPM, Arch). | Auto update, in-app upgrade |
| **Restart to Update** | The action that hands a verified package to the updater and exits the launcher. | Update now, apply update |
| **View Update** | The action that opens the update notes. | Show changelog |
| **Open Release Page** | The fallback action that opens the release page in the browser when no verifiable package is available. | Manual download |
| **In-app update unavailable** | The state where this host cannot apply an update itself, always with the cause the verdict reported: an unsupported platform, an installation missing the required update tool (such as the updater helper, or the Linux package manager, terminal, and `sudo`), or a release with no verifiable package. The dialog names that cause before download and the primary action is **Open Release Page**. | Not supported, download manually, this device cannot |

### Game tasks

| Term | Definition | Aliases to avoid |
| --- | --- | --- |
| **Operation panel** | The persistent main-window surface showing game state and the next available action. | Install panel, progress panel |
| **Task dialog** | The modal surface for choosing and submitting installation preparation. | Task center, task history |
| **Task progress card** | The compact non-modal surface above the primary game action, showing stage progress, transferred/total download size, speed, controls and the retained result without expandable details. | Task center, task history |
| **Task result** | The completion, stop or failure outcome retained for the current launcher session. | History record |

### Appearance, status and general terms

| Term | Definition | Aliases to avoid |
| --- | --- | --- |
| **Status panel** | The optional bottom status area showing game session, launch verification, network, download source and version. Its choices are Hidden and Compact. | Status bar, status row |
| **Motion** | The launcher's animation behavior: Follow system, Full motion, or Reduced motion. It governs interface animation, automatic banner rotation and video background playback. | Animation setting, effects |
| **Close behavior** | What the launcher's close button does: minimize to tray or exit. It does not define what the operating system's own close gesture does. | Window close setting, exit setting |
| **After game launch** | What the launcher does once the game starts: keep the window open, minimize to tray, or exit the launcher. | Launch completed action, post-launch behavior |
| **Game window mode** | How the game window starts when launched: follow game settings (default, appends nothing), fullscreen (appends fullscreen and borderless-window arguments in memory), windowed, or (Windows only) maximized and minimized. Maximized and minimized are applied through OS window operations after the game's Unity main window appears; game files and the game process are not changed. | Window mode dropdown, borderless launch |
| **Follow game settings** | The default game window mode, which leaves the game's own window mode untouched by adding no launch arguments. | Default window mode |
| **Windowed launch** | The windowed game window mode, which appends Unity windowed-mode arguments to the launch command only; game files and the shared installation configuration are not changed. | Window mode, borderless launch |
| **Window size** | Width × height in pixels used when starting the game in a window. | Resolution, display size |
| **Window size source** | Whether the windowed game window follows the launcher's client area captured at launch or uses a custom width and height. | Resolution source |
| **Video background** | A custom video rendered behind launcher surfaces instead of a static wallpaper. | Animated wallpaper |
| **Video background volume** | The persisted video volume from 0 to 100, defaulting to 0. | Media volume |
| **Mute video background** | The independent mute switch that keeps the chosen volume for later. | Disable audio |
| **Remote** | Content loaded over the network, such as a remote wallpaper or notice. | Online |
| **Banner** | A promotional image or news banner; not an event or activity. | Event, activity |
| **Fatal** | The log severity for fatal errors; the same translation applies to log filters and log-level settings. | Critical |
| **Game starting** | The session-status state after launch is requested and before the game is confirmed running. | Launching |
| **Game running** | The session-status state after the game process family is confirmed present. | Playing |
| **Game exited** | The session-status state after the game process family is confirmed absent. | Closed |
| **Terminate Game** | The explicit, user-confirmed action that force-terminates the tracked game host and running game process family. | Kill game, force quit |
| **User Agreement and Privacy Policy** | The legal documents accepted in the setup wizard and re-presented when their version changes; the Chinese versions are authoritative. | Terms of service, EULA, privacy notice |

### Proxy modes

| Mode | Definition | Aliases to avoid |
| --- | --- | --- |
| **Automatic system proxy** | The launcher's default network behavior, backed by the runtime's system proxy selection. | 跟随系统 |
| **Direct connection** | A connection that explicitly bypasses every proxy. | 直连、直接 |
| **System proxy (prefer manual settings)** | The explicitly configured operating-system proxy, falling back to automatic system proxy detection when no explicit proxy exists. | 已配置的系统代理、設定済みシステムプロキシ |

## 规范译名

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

- Prefer the natural localized name; do not append the English source term mechanically.
- A first explanation or dangerous confirmation may keep `Manifest` in parentheses after “文件清单”/“檔案清單”; short labels use only the localized name. Japanese uses “マニフェスト” without a repeated English term.
- Automatic language selection uses the localized `languageAuto` value; never build it by appending a fixed English `(Auto)` suffix.
- `banner`/`banners` mean **Banner**, not an event or activity. Chinese copy uses “横幅”/“橫幅”.
- Log filters and log-level settings use the same **Fatal** translation within each language.
- Download-source sentence copy uses the full term: “Cafe 下载源 / Cafe 下載來源 / Cafe ダウンロードソース / Cafe download source” and “官方下载源 / 官方下載來源 / 公式ダウンロードソース / Official download source”. Bare display names (“Cafe”, “官方”, “Official”, “公式”) are only for option labels, buttons, and status-bar values. Do not shorten to “Cafe 源 / Cafe 來源 / Cafe ソース” or call it a “Cafe CDN / CDN サーバー”; the setting selects a provider, not a network route.
- The localized-resources term must say what the resources are localized to: zh-Hans “汉化资源”, zh-Hant “中文化資源”, ja “中国語化リソース”, en “Chinese-localized resources”. Do not use bare “本地化资源 / 本地化資源 / ローカライズリソース” in user-facing copy.
- **Status panel** refers to the whole optional bottom area. Do not call it “状态栏”/“狀態列”/“ステータスバー”, and do not use those names for the session-status row inside it.
- **Motion** is the setting; “动效”/“動效”/“モーション効果” are internal design terms (Fluent motion layer), not the user-facing setting name. “Reduce motion” copy follows the shipped “减少动态效果”/“減少動態效果”/“モーションを減らす”, not “无动画”.
- Keep **Close behavior** and **After game launch** separate in every language. “Exit” in close behavior means exiting the launcher; “Exit launcher” after a game launch must name the launcher explicitly.
- Do not use the middle dot (`·`) to separate ordinary interface copy. Use natural punctuation or separate layout fields; preserve proper names and externally supplied data.

## 保留词与外部内容

- Keep `UID`, `CDN`, `API`, `Cafe Launcher`, and file names exactly as supplied; do not translate, recase, or respell them.
- Keep dynamic server-provided content unchanged. These rules apply only to launcher-owned interface copy.

## 概念关系

- A **game installation** has one local **manifest**; a **download source** supplies remote manifests and patch files.
- **Launch verification** checks an installation before launch; **repair** restores it against the selected download source.
- The **Resource Panel** manages **Chinese-localized resources** when the **Cafe download source** is selected. UID selection is saved locally; resource preferences are stored by the service and do not directly rewrite game files.
- An **update channel** decides which launcher releases are offered. A **launcher self-update** installs one only after verifying it against the release checksum manifest; otherwise the state is **in-app update unavailable** and the exit is **Open Release Page**.
- The stable channel (“稳定版”) and the 正式版 label on download badges name the same release track; keep each label where it ships.
- The **status panel** shows game session status, launch verification, network, download source and version. The game **session status** (starting/running/exited) is separate from **launch verification**.
