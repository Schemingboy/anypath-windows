# AnyPath Windows 原生移植 架构与关键决策

## 分层

```text
WPF 托盘 / 弹窗 / 设置 / Toast
        │
        ├─ App.xaml.cs（生命周期、单实例、热键、历史写入）
        ├─ CaptureCoordinator（场景路由）
        │    ├─ ExplorerCapture        Shell COM / UIA / CF_HDROP
        │    ├─ EditorDocumentResolver 标题 / 最近文件 / 工作区 / 行号
        │    ├─ BrowserCapture + BrowserElementPicker
        │    ├─ TextContextExtractor   UIA 文本树 + 标签切片
        │    ├─ ChatFileResolver       文件名 + 大小 + 下载目录
        │    └─ MediaResolver + OpenFileHandleResolver
        ├─ Core（配置 / 剪贴板 / 历史 / 路径 / 快捷键）
        ├─ Web（TcpListener HTTP + 内嵌历史面板）
        └─ Interop（user32 / kernel32 / ntdll / dwmapi）
```

## 关键决策

### 决策 1：.NET 8 + WPF，而不是 Python/PyObjC 迁移

- 选择：.NET 8 WPF，框架依赖目录 + NSIS 安装包（内置运行时安装器）。
- 放弃：Python 复刻 + pywin32；单文件自包含发布。
- 理由：Windows 托盘、全局热键、剪贴板、UI Automation、Shell COM 都在 .NET 内可直接使用；目录发布能避免单文件宿主的 UIA 退化。
- 代价：需要 Windows Desktop Runtime；安装包内置了 8.0.28 x64。

### 决策 2：不使用浏览器扩展

- 选择：浏览器网页拾取走 UI Automation，默认零扩展。
- 放弃：Chrome MV3 扩展 + WebSocket。
- 理由：原项目的核心设计原则之一是零浏览器扩展；UIA 能读取 Chromium/Edge 的元素树，虽然无法拿到 DOM `src`，但可提供角色/名称/id/边界和可访问定位符。
- 代价：没有精确 CSS/XPath 时只给 `Locator`；媒体直链依赖剪贴板 HTML。

### 决策 3：发布为目录，不开启 `PublishSingleFile`

- 选择：`dotnet publish -p:SelfContained=false` 输出目录；安装包负责运行时。
- 放弃：单文件自包含 exe。
- 理由：实测自包含单文件/目录下，`System.Windows.Automation` 只能看到顶层窗口（0 个 Edit 子元素）；框架依赖运行时下同一探针能读到 55 个后代、2 个地址栏 Edit。为保证浏览器/编辑器功能，必须使用共享 WindowsDesktop 运行时。
- 代价：安装包需要携带 58MB 运行时安装器；应用目录 5 个文件（含 LICENSE）、约 461KB。

### 决策 4：剪贴板读取优先 Win32，而不是 WPF `Clipboard`

- 选择：CF_UNICODETEXT / CF_HDROP / HTML Format 走 Win32 `OpenClipboard`，写入也优先 Win32。
- 放弃：全部依赖 `System.Windows.Clipboard`。
- 理由：WPF 的 rich clipboard 读取（HTML/图片）在部分会话留下 OLE 锁，导致后续 `SetDataObject` 报 `CLIPBRD_E_CANT_OPEN`；Win32 路径稳定且支持纯文本写入。
- 代价：DIB 图片仍由 WPF 处理（仅在需要时调用），HTML 解析需要自己拼。

### 决策 5：UIA 调用加超时，禁止对 Chromium/RichEdit 调 `TextPatternRange.GetText`

- 选择：`UiAutomationUtil.WithTimeout` 包装 `FindAll`/`FindFirst`/选区；只对终端控件做 TextPattern。
- 放弃：直接同步遍历所有 UIA 节点。
- 理由：Chromium 和 RichEdit provider 在部分版本会阻塞数百毫秒甚至崩溃（AccessViolation，不可捕获）；托盘应用不能因此卡死。
- 代价：极慢的 provider 会退化为剪贴板通道。

### 决策 6：历史条目以“捕获文件”为 card，原路径另存

- 选择：文本/网页捕获落盘为 `.md`，历史里保存 `.md` 路径；`original_paths` 保存原始文件/媒体路径。
- 理由：与 macOS 原版一致；拖出时仍可拖原始文件；历史面板能预览正文。
- 代价：捕获目录需要清理（200 个文件滚动）。

## 数据流

```text
热键 Ctrl+2
  → ForegroundApp.Get
  → Browser / Explorer / 文档编辑器 / 聊天 / 媒体 / 通用文本
  → 选择：Shell COM / UIA / 剪贴板 / 打开句柄 / 最近文件
  → ResolvedResult（paths + source + formatted_text + card_paths）
  → 剪贴板纯文本
  → 历史 JSON + captures/*.md|png
  → 托盘历史 / 本地 Web 面板
```

## 平台 / 环境差异

| 差异点 | 处理方式 |
|---|---|
| `⌘2` | 映射 `Ctrl+2`，设置中可重录 |
| Finder | 资源管理器 Shell COM；UIA 和 CF_HDROP 兜底 |
| Apple Events JS 注入 | 无；UIA 元素树 + Text Fragment |
| macOS AX | Windows UI Automation；控件角色不同，标签映射在 `TextContextExtractor` |
| macOS 菜单栏 | 系统托盘 + WPF 历史弹窗 |
| `~` 路径 | Windows 绝对路径 / UNC；`~/` 展开为用户目录 |
| `.dmg` | NSIS 安装包，内置 .NET 8 Desktop Runtime |

## 已知脆弱点

- **UIA provider 差异**：不同 Chromium/Electron 版本的 Accessibility 开关状态不同；如果页面关闭了无障碍树，浏览器只能走地址栏+剪贴板兜底。
- **资源管理器 COM**：Windows 11 多标签/特殊虚拟文件夹下 `Shell.Application.Windows()` 可能拒绝访问；已有 UIA 与 CF_HDROP 兜底。
- **剪贴板竞争**：其他剪贴板管理器可能长时间占用；`SetPlainText` 重试后返回失败并 Toast 提示。
- **聊天文件卡片**：微信/QQ 目录结构随版本变化；找不到时明确返回无结果，不生成假路径。
- **行号定位**：同一文件重复短行会命中首次出现处；选中整句/多行更可靠（与原版一致）。
- **单文件发布回归**：若未来改回 `PublishSingleFile=true`，浏览器/编辑器 UIA 会静默退化；`scripts/verify-structure.ps1` 明确禁止该属性。
