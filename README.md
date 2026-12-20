<div align="center">
  <img src="Assets/anypath-256.png" alt="AnyPath Logo" width="72" height="72" />
  <h1>AnyPath for Windows</h1>
  <p>
    <strong>让 AI 和你看向同一处。</strong><br/>
    You and AI, on the same page.
  </p>
  <p>
    这一行代码，那一段对话，还有刚才的网页。用 AnyPath 逐一收集，一次粘贴。
  </p>
  <p>
    <img src="https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-0078D6?logo=windows&logoColor=white" alt="Windows 10/11 x64" />
    <img src="https://img.shields.io/badge/Zero_Extension-Standalone_App-10b981" alt="Zero Extension" />
    <img src="https://img.shields.io/badge/100%25_Local-No_Cloud-0284c7" alt="100% Local" />
    <img src="https://img.shields.io/badge/License-MIT-blue" alt="MIT License" />
  </p>
  <p>
    <a href="#下载与安装">下载安装</a> ·
    <a href="#支持哪些场景">使用场景</a> ·
    <a href="#历史记录与快捷操作">历史面板</a> ·
    <a href="#隐私与使用说明">隐私与说明</a> ·
    <a href="#致谢与开源协议">致谢与协议</a>
  </p>
</div>

---

## 为什么需要 AnyPath？

平时把本地内容喂给 AI（Claude Code、Cursor、Codex、Antigravity 等）时，系统自带的复制粘贴经常帮倒忙：

| 常见场景 | 普通 `Ctrl+C → Ctrl+V` | 按一下 `Alt + 2` |
| --- | --- | --- |
| **大视频 / 文件夹 / 多选文件** | 粘贴成文件对象，触发上传限制或报错 | 直接得到干净的纯文本绝对路径（多选自动按行排列） |
| **编辑器里的代码片段** | 只贴了零散几行，AI 不知道在哪个文件、第几行 | 匹配到选文后附行号，如 `C:\project\app.py#L24-L38` |
| **聊天软件 / 终端里的一句话** | 断章取义，缺少前后上下文 | 保存为 Markdown 卡片并复制路径。能可靠读取终端选区时补充上下文 |
| **网页报错 / 页面组件** | 需要截图、贴链接，或者装各种浏览器插件 | 无需装扩展，保存选文和可核实的网页位置 |

AnyPath 常驻系统托盘。粘贴本机路径后，有文件读取权限的本地 AI 工具可以打开它。如果对方无法访问你的电脑，请直接粘贴正文或按需上传文件。

---

## 下载与安装

前往 [**Releases**](https://github.com/Schemingboy/anypath-windows/releases/latest) 下载最新版本：

- **安装版（推荐）**：`AnyPath-Setup-版本号.exe`
  包含 .NET 8 桌面运行时。安装完成后，从开始菜单启动 AnyPath。更新前请先保存收集栏并退出旧版。1.1.0 的旧卸载程序会递归清理安装目录，建议直接覆盖安装。
- **免安装版**：`AnyPath-Portable-版本号.zip`
  解压即用（需本机已安装 .NET 8 Desktop Runtime）。

> 安装包未做商业代码签名。遇到 SmartScreen 提示，请先确认来自官方仓库，并对照发布页的 `SHA256SUMS.txt` 校验文件。

---

## 支持哪些场景

按下全局快捷键（新装默认 `Alt + 2`，兼容旧版 `Ctrl + 2`，可在设置里改成任意组合键），AnyPath 会自动识别你当前正在使用的窗口：

- **资源管理器**：选中单个或多个文件/文件夹，直接复制绝对路径；没选中任何文件时，复制当前打开的文件夹路径。
- **代码编辑器与文档**（VS Code、Cursor、Windsurf、记事本、Office 等）：选中几行代码或文本，匹配到文件中的选文后可附带行号 `#Lx` / `#Lx-Ly`。
- **Obsidian → Codex**　在桌面版启用官方 CLI，在 Markdown 编辑或阅读视图选中一处，按捕获键，把卡片路径粘贴给本地 Codex 提问。AnyPath 核对文件、版本、位置和选文，卡片保留原文。Agent 可只查标题、段落、上一块或下一块。原句歧义或证据缺失时应说明无法确定。需要 Codex 能读本机文件并运行 dotnet，定位信息保存在本机 NTFS 文件流中。 无选区时复制当前笔记路径。阅读视图中的复杂排版无法与源码逐字对应时仅保留摘录。
- **浏览器**（Edge、Chrome、Brave、Firefox、Arc 等）：
  - **跨应用选区引用**　在 Chrome 选中原话，按捕获键，粘贴路径给本机 Codex。问「这里的它指谁」时，可按需只取捕获当时的标题、所在块、相邻块或表格行。卡片保留原文和时间，网址省去查询参数和片段。局部快照存在卡片的本机 NTFS 文件流，跨盘复制可能丢失。
  - **核对当前网页**　明确问「现在页面还能证实吗」。原浏览器窗口须保持这张标签页可见，运行查证命令的进程要能访问该桌面。按卡片在范围参数后加 `live`，只核对同一文档中仍能唯一对应的原块和标题。页面刷新、内容改变、只读环境无法访问窗口时，旧快照只能证明当时看到的内容。多块选区或复杂排版无法核实时仅保留摘录。
  - **未选中文字**：进入悬浮元素拾取模式——鼠标指哪选哪，**滚轮**或 `↑` / `↓`（`W` / `S`）切换父子范围，左键确认，再按一次快捷键抓整页，`Esc` 或右键退出。
- **微信 / QQ / 终端 / 通用软件**：
  - 选中文字后保存本地 Markdown。通过剪贴板取得的选文会去除首尾空白，只记录选文。可靠的终端选区可附带邻近文字。窗口标题只能辅助辨认来源。
  - 复制图片：自动存为本地 PNG 并复制路径；
  - 微信 / QQ 已下载的文件卡片：自动反查本地下载目录中的真实文件路径。
- **本地音视频播放器**（VLC、PotPlayer 等）：直接拿到当前正在播放文件的本地真实路径。

---

## 把几份材料一起交给 AI

单份材料照常按 `Alt + 2`。遇到多个同名附件、重复选文或无法确认的来源，先核对完整路径、行号和相邻行，按 Esc 可取消。

1. 按 `Alt + 3` 或从托盘打开「收集栏」，切回原应用依次按 `Alt + 2` 追加目录、代码或网页，也可以拖入文件或在历史弹窗中连续添加。
   点击「从历史加入」，历史在左侧展开。两个面板同宽同高，空间充足时收集栏保持原位。再次点击「收起历史」返回单栏。
2. 用上下箭头调整顺序，下半区实时预览最终文本，勾选「仅路径」可去掉 Markdown 标题。点击顶栏「置顶」可将窗口固定在最前。
3. 点「合并复制」或按 `Ctrl + Enter`，切回 AI 工具粘贴。复制成功后自动暂停收集。找不到文件时，先移除或重新加入对应材料。

最小化保持静默收集，关窗暂停并保留当前列表，重开时自动继续。清空采用二次点击确认，只移除收集栏引用，不影响原文件和历史记录。退出程序后收集栏清空。取消或收集后，程序会尝试恢复原剪贴板中的纯文本。图片、富文本和文件列表无法完整恢复。

## 历史记录与快捷操作

### 图文试用

右击托盘图标选择「图文试用 · 10 分钟」。在 Chrome 中选中文字后按 `Alt + 5`，只在同一标题范围找到一张合适的可见图片时尝试附图。没有选中文字时，指向图片或按钮再按键可单独保存局部截图。请在分享前核对画面，确认图与原话有关。

试用需要标准路径安装的 x64 .NET 8 桌面运行时。十分钟到期或退出主程序后，临时快捷键自动释放。当前只支持回看图片快照。图文引用与 PNG 保存在 `%LOCALAPPDATA%\AnyPath\VisualTrial\captures\`，试用结束后可自行清理。

### 托盘历史弹窗

按 `Alt + E` 或单击托盘图标打开历史。重复按键、切换应用和复制都保留窗口。双栏的 × 仅关闭相应一栏。拖动边缘调整的大小会在下次打开恢复。

- **直接打字 / 分类筛选**：即时搜索并按全部、文件、网页、文本、图片分段筛选；
- **单击 / `Enter` / 数字键 `1–9`**：一键重新复制路径，复制后继续保留窗口；
- **连续加入收集栏**：点击行末加号或按 `Ctrl + Enter`，不关窗连续加入多条；
- **按住拖出**：直接把记录拖进聊天框、终端或编辑器，拖出真实文件或路径；
- **`Ctrl + O` / 行内定位图标**：在资源管理器中定位该文件；
- **`Delete`**：删除选中记录；**`Esc`**：清空搜索或关闭窗口。

### 内置网页历史面板

从托盘或设置中打开 `http://127.0.0.1:17321/`，适合整理与回看较长记录：

- 按 **网页 / 图片 / 媒体 / 文本 / 文件** 分段筛选与全文搜索；
- 每次捕获实时同步到页面，无需手动刷新；
- 支持键盘操作：`/` 搜索、`↑` `↓` 选择、`Enter` 复制路径、`Space` 原地展开或收起详情、`Delete` 删除；展开详情后可直接复制完整正文。

---

## 隐私与使用说明

- **100% 本地运行**：无账号、无广告、无联网请求、无任何遥测；配置保存在 `%APPDATA%\AnyPath\`，历史与捕获卡片保存在 `%LOCALAPPDATA%\AnyPath\`。
- **截图由你触发**　普通选文不截屏。图文试用期间按下 Alt+5 时，程序会在内存中核对浏览器窗口与目标区域的画面，只保存目标区域的 PNG。文字引用可能包含局部上下文。把卡片交给 AI 后，读取和上传范围取决于你使用的 AI 工具。
- **终端防误触**：在终端类应用里不会自动模拟 `Ctrl+C`（避免打断正在执行的命令），请先选中文字再按快捷键。
- **管理员窗口**：如果目标软件以管理员身份运行，AnyPath 也需要以管理员身份运行才能读取其内容。
- **网页拾取边界**：坚持零浏览器扩展方案，若个别网页关闭了无障碍树，会自动退回保存当前页面链接与标题；不伪造不可得的定位信息。
- **外观与反馈**　在收集栏右上角「设置」的顶部可选择跟随系统、浅色、深色。启动成功保持静默。右键托盘图标打开「设置」，可更改快捷键、提示、路径引号、历史条数及开机自启。

---

<details>
<summary><strong>从源码构建（开发者）</strong></summary>

环境要求：Windows 10/11 x64、[.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)。

```powershell
# 编译 Release（保持目录发布形态，不要开启 PublishSingleFile）
dotnet build .\AnyPath.csproj -c Release -p:SelfContained=false

# 运行自动化测试
dotnet run --project .\tests\AnyPath.SelfTest\AnyPath.SelfTest.csproj -c Release

# 发布可运行目录
dotnet publish .\AnyPath.csproj -c Release -p:SelfContained=false -p:PublishSingleFile=false -o .\dist\AnyPath-Framework
```

安装包构建步骤见 [installer/README.md](installer/README.md)。

可在构建目录运行 `AnyPath.exe --preview` 体验示例收集栏。预览使用独立数据，复制只显示反馈。可加 `--history`、`--settings` 或 `--dark`。对比交互时分别加 `--separate`（独立双窗）、`--center`（展开居中）、`--history --blur`（搜索失焦关闭）。

</details>

---

## 致谢与开源协议

本项目是面向 Windows 用户的**社区独立原生移植版**，产品思路与交互体验深受 macOS 原版 [**m1kasaz/anypath**](https://github.com/m1kasaz/anypath)（MIT License）启发，与原作者无官方隶属或背书关系。

本项目遵循 **MIT License** 开源，完整版权声明与第三方说明见 [LICENSE](LICENSE) 与 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
