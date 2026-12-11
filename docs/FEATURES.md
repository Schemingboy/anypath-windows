# AnyPath Windows 原生移植 功能规格与复刻映射

## 证据来源

- `E1`：public-repo `m1kasaz/anypath`，commit `623d3b416a115e8e3571e81d10db4fd00de61641`，2026-12-11 抓取。
- 原文副本：`work\anypath\evidence\upstream\`（README / pyproject / macos / tests / packaging）。
- `E2`：Windows 平台语义：Win32 `RegisterHotKey`、Shell COM、UI Automation、CF_HDROP / CF_DIB、`NtQuerySystemInformation`、`GetFinalPathNameByHandle`。

## 原文功能项 → 实现落点

| # | 原文功能 | 语义 | 实现文件 | 验证方式 |
|---|---|---|---|---|
| F1 | 全局快捷键 `⌘2` | Windows 映射为 `Ctrl+2`；可在设置中录制、重置、检测冲突 | `Core/HotkeyManager.cs`、`Core/Shortcut.cs`、`UI/SettingsWindow.xaml.cs` | 注册与冲突日志；设置窗口录制；`--capture-now` 实机 |
| F2 | Finder 单/多选文件 | 资源管理器当前选区绝对路径，多选按行输出 | `Capture/ExplorerCapture.cs` | Shell COM、UIA、CF_HDROP 三通道；`--capture-now` 实机 |
| F3 | Finder 无选区当前文件夹 | 返回当前目录绝对路径 | `Capture/ExplorerCapture.cs` | 代码审查 + 失败回退 |
| F4 | 编辑器行号定位 | 选中文本/光标行 → `path#Lx` / `path#Lx-Ly` | `Capture/EditorDocumentResolver.cs`、`Core/PathUtil.cs` | VS Code 实机选中 6 行 → `#L1-L6`；自检单行/多行 |
| F5 | 编辑器文档路径恢复 | 窗口标题 + 最近文件快捷方式 + 命令行 + 同名候选消歧 | `Capture/EditorDocumentResolver.cs` | VS Code / Notepad 实机；最近快捷方式解析 |
| F6 | 浏览器选中文字 | 生成 `#:~:text=` Text Fragment，落盘 Markdown | `Capture/BrowserCapture.cs` | Edge 文件页实机；自检 URL 编码 |
| F7 | 浏览器无选字元素拾取 | UIA 元素树悬停/点击；滚轮/↑↓/WS 调层级；再按热键抓整页；Esc 退出；静止零闪烁 + 钩子零阻塞 | `Capture/BrowserElementPicker.cs` | 代码审查；DPI 换算与钩子隔离 |
| F8 | 网页元素路径 | URL、Title、Selector/Locator、XPath（可推导时）、Text、Bounds | `Capture/BrowserElementPicker.cs`、`Capture/UiAutomationUtil.cs` | Edge 实机；Locator 代码审查 |
| F9 | 网页页面路径 | 未开拾取或受限页面时保存 URL + Title | `Capture/BrowserCapture.cs` | Edge 实机 → `web_*.md` |
| F10 | 终端 / 聊天 / 通用文本选中 | 落盘 `## Selected` + `## Surrounding Context`，带 `[Heading]/[Meta]/[File]/[Link]/[Text]/[Selected]` 标签 | `Capture/TextContextExtractor.cs`、`Core/PathUtil.cs` | 自检 31 项；Windows Terminal 实机 |
| F11 | 微信 / QQ 图片 | 剪贴板位图保存为 `img_*.png` | `Core/ClipboardService.cs`、`Core/PathUtil.cs` | 代码审查；剪贴板读取（未实机微信/QQ） |
| F12 | 微信 / QQ 文件卡片 | 文件名 + 大小匹配下载目录，忽略未下载/过期 | `Capture/ChatFileResolver.cs` | 自检卡片解析；目录搜索 |
| F13 | 本地视频真实路径 | 打开文件句柄枚举；标题/命令行/最近文件兜底 | `Capture/OpenFileHandleResolver.cs`、`Capture/MediaResolver.cs` | 代码审查；媒体玩家检测（未实机/未自动化） |
| F14 | 托盘历史单击复制 | 托盘弹出历史，内置实时搜索、`1-9`/方向键/Enter 复制、`Ctrl+O` 定位、`Del` 删除，单击写入纯文本路径 | `UI/TrayIcon.cs`、`UI/HistoryPopup.xaml` | 实机托盘弹窗 + 键盘/多屏定位 |
| F15 | 托盘历史拖出 | 行拖拽产生 `FileDrop` + `UnicodeText`，可拖入聊天/终端/编辑器 | `UI/HistoryPopup.xaml.cs` | 代码审查；拖拽事件 |
| F16 | 内置历史面板 | 分类/搜索/详情/复制(路径与正文)/定位/删除/清空；SSE 实时推送 + 全键盘导航 | `Web/LocalServer.cs`、`Web/index.html` | 实时 HTTP 回归 + 85 项自检 |
| F17 | 历史去重与滚动上限 | 按原文或 `captured-text` 正文签名去重；存储默认 20 条，托盘可见 12 条，Web 面板最多 200 条 | `Core/HistoryStore.cs` | 自检去重；配置 |
| F18 | 快照保留 200 个 | 捕获目录按 mtime 滚动清理 | `Core/PathUtil.cs` | 代码审查（未自动化） |
| F19 | 配置与开机启动 | JSON 配置、HKCU Run、通知开关、路径引号 | `Core/AppConfig.cs`、`Core/StartupManager.cs` | 设置窗口实机；注册表 |
| F20 | 本地回环桥接 | `127.0.0.1:17321` HTTP API；同源读取，无 CORS 通配 | `Web/LocalServer.cs` | `/health`、`/api/items`、`/capture` 实机 |
| F21 | 本地 `/capture` 桥接 | 浏览器/脚本通过本地 POST 提交网页载荷；magic clipboard 未实现 | `Web/LocalServer.cs` | `/capture` 大小写 JSON 实机；无扩展 |
| F22 | 权限/边界提示 | 快捷键冲突、UIA 限制、剪贴板占用、截断提示 | `App.xaml.cs`、`UI/ToastWindow.cs` | 实机通知/日志 |

## 实现中补齐的隐式能力

- `F23`：DPI 感知（PerMonitorV2 manifest、物理像素 UIA 矩形、多显示器 `MonitorFromPoint`/`GetDpiForMonitor` 弹窗与 Toast 定位）。
- `F24`：单实例 + 第二次启动唤起历史面板；专用 STA 捕获 worker 不阻塞 UI 线程。
- `F25`：`--diagnose` / `--capture-now` / `ANYPATH_TARGET_PID` 自动化验收入口。
- `F26`：深色/浅色主题启动时读取并监听 `SystemEvents.UserPreferenceChanged` 实时刷新。
- `F27`：捕获目录、配置文件、日志路径与原子写。

## 边界说明（必须明说的部分）

- **Windows 没有 Apple Events JS 注入**：浏览器拾取器基于 UI Automation，不安装浏览器扩展。
  - 有 DOM `id` / class 映射时给 `Selector`；
  - 其余给 `Locator`（role/name/id），不伪造 CSS/XPath；
  - 无扩展时无法读取 `<img>/<video>` 的 `src` 真实 URL，除非剪贴板 HTML 已带媒体地址。
- **UIA provider 差异**：Chromium / RichEdit 的 `TextPatternRange.GetText` 在部分版本会触发 AccessViolation；代码不调用这两类 provider 的 TextPattern，浏览器选取走 Ctrl+C，UWP 记事本走剪贴板 / 最近文件路径。
- **终端 Ctrl+C**：不自动发送，避免中断命令；选中文本后按快捷键。
- **管理员程序**：UIA 同完整性级别可读；目标以管理员运行时需同权限运行 AnyPath。
- **受 DRM 保护的流媒体**：不做解密，不提供假入口；拿不到真实路径时明确报错。
- **单文件发布禁用**：实测单文件宿主下 UIA 客户端只返回顶层窗口，因此发布为目录形态（安装包内仍是标准目录安装）。

## 与目标的刻意差异

| 项 | 目标 | 本项目 | 原因 |
|---|---|---|---|
| 快捷键 | `⌘2` | `Ctrl+2` | Windows 键盘约定 |
| 浏览器元素选择器 | CSS Selector + XPath + Media src | Selector（可推导）+ Locator + XPath（可推导） | 无 Apple Events JS 注入；不伪造定位信息 |
| 浏览器元素拾取 | AppleScript JS 注入 | Windows UI Automation | 平台无对应注入接口；UIA 是系统级可访问性树 |
| 菜单栏 | macOS NSMenu + SF Symbols | 系统托盘 + WPF 历史弹窗 | Windows 原生形态 |
| 发布形态 | `.dmg` | NSIS 安装包（内置 .NET 8 Desktop Runtime） | Windows 分发习惯 |
