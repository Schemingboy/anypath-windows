<div align="center">
  <img src="Assets/anypath-256.png" alt="AnyPath Logo" width="72" height="72" />
  <h1>AnyPath for Windows</h1>
  <p>
    <strong>按一下 <code>Ctrl + 2</code>，把电脑上任意文件、代码行、聊天记录或网页位置，变成 AI 工具能直接读懂的纯文本路径。</strong>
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

| 常见场景 | 普通 `Ctrl+C → Ctrl+V` | 按一下 `Ctrl + 2` |
| --- | --- | --- |
| **大视频 / 文件夹 / 多选文件** | 粘贴成文件对象，触发上传限制或报错 | 直接得到干净的纯文本绝对路径（多选自动按行排列） |
| **编辑器里的代码片段** | 只贴了零散几行，AI 不知道在哪个文件、第几行 | 输出精确坐标：`C:\project\app.py#L24-L38` |
| **聊天软件 / 终端里的一句话** | 断章取义，缺少前后上下文 | 自动保存为带前后文脉络的 Markdown 卡片并复制路径 |
| **网页报错 / 页面组件** | 需要截图、贴链接，或者装各种浏览器插件 | 无需装扩展，直接输出高亮锚点链接或页面元素位置 |

**核心理念**：一个安静待在系统托盘里的原生小工具——**不装浏览器扩展、不配命令行、不连云端**。剪贴板里永远是干净的纯文本路径，任何 AI 工具都能直接读取。

---

## 下载与安装

前往 [**Releases**](https://github.com/Schemingboy/anypath-windows/releases/latest) 下载最新版本：

- **安装版（推荐）**：`AnyPath-Setup-1.1.0.exe`
  双击一路下一步即可。安装包已自带运行所需的 .NET 8 桌面运行时，装完在系统托盘看到蓝色 `/` 图标就能直接用。
- **免安装版**：`AnyPath-Portable-1.1.0.zip`
  解压即用（需本机已安装 .NET 8 Desktop Runtime）。

> **关于 SmartScreen 提示**：个人开源项目未购买商业代码签名，首次运行若弹出 Windows 安全提醒，点「更多信息 → 仍要运行」即可。所有发布包均由 GitHub Actions 从公开源码自动构建，可在 Release 页面通过 `SHA256SUMS.txt` 核验完整性。

---

## 支持哪些场景

按下全局快捷键（默认 `Ctrl + 2`，可在设置里改成任意习惯的组合键），AnyPath 会自动识别你当前正在使用的窗口：

- **资源管理器**：选中单个或多个文件/文件夹，直接复制绝对路径；没选中任何文件时，复制当前打开的文件夹路径。
- **代码编辑器与文档**（VS Code、Cursor、Windsurf、记事本、Obsidian、Office 等）：选中几行代码或文本，自动附带精确行号 `#Lx` / `#Lx-Ly`。
- **浏览器**（Edge、Chrome、Brave、Firefox、Arc 等）：
  - **已选中文字**：生成带高亮定位锚点（`#:~:text=`）的页面链接与上下文卡片；
  - **未选中文字**：进入悬浮元素拾取模式——鼠标指哪选哪，**滚轮**或 `↑` / `↓`（`W` / `S`）切换父子范围，左键确认，再按一次快捷键抓整页，`Esc` 或右键退出。
- **微信 / QQ / 终端 / 通用软件**：
  - 选中文字：保存为带有前后文上下文的 Markdown 卡片；
  - 复制图片：自动存为本地 PNG 并复制路径；
  - 微信 / QQ 已下载的文件卡片：自动反查本地下载目录中的真实文件路径。
- **本地音视频播放器**（VLC、PotPlayer 等）：直接拿到当前正在播放文件的本地真实路径。

---

## 历史记录与快捷操作

### 托盘历史弹窗

点击系统托盘图标随时调出最近记录：

- **直接打字**：即时搜索历史记录；
- **单击 / `Enter` / 数字键 `1–9`**：一键重新复制路径；
- **按住拖出**：直接把记录拖进聊天框、终端或编辑器，拖出真实文件或路径；
- **`Ctrl + O`**：在资源管理器中定位该文件；
- **`Delete`**：删除选中记录；**`Esc`**：清空搜索或关闭窗口。

### 内置网页历史面板

从托盘或设置中打开 `http://127.0.0.1:17321/`，适合整理与回看较长记录：

- 按 **网页 / 图片 / 媒体 / 文本 / 文件** 分类筛选与全文搜索；
- 每次捕获实时同步到页面，无需手动刷新；
- 支持键盘操作：`/` 搜索、`↑` `↓` 选择、`Enter` 复制路径、`Space` 查看详情、`Delete` 删除；详情弹窗支持一键复制路径或完整正文。

---

## 隐私与使用说明

- **100% 本地运行**：无账号、无广告、无联网请求、无任何遥测；配置保存在 `%APPDATA%\AnyPath\`，历史与捕获卡片保存在 `%LOCALAPPDATA%\AnyPath\`。
- **不录屏、不截屏**：不做屏幕像素识别，仅读取你主动选中的内容或系统无障碍信息。
- **终端防误触**：在终端类应用里不会自动模拟 `Ctrl+C`（避免打断正在执行的命令），请先选中文字再按快捷键。
- **管理员窗口**：如果目标软件以管理员身份运行，AnyPath 也需要以管理员身份运行才能读取其内容。
- **网页拾取边界**：坚持零浏览器扩展方案，若个别网页关闭了无障碍树，会自动退回保存当前页面链接与标题；不伪造不可得的定位信息。
- **自定义选项**：托盘右键 →「设置」可重新录制快捷键、开启“路径含空格加双引号”、开关轻提示、设置历史保留条数与开机自启，外观自动跟随 Windows 深色/浅色主题实时切换。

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

</details>

---

## 致谢与开源协议

本项目是面向 Windows 用户的**社区独立原生移植版**，产品思路与交互体验深受 macOS 原版 [**m1kasaz/anypath**](https://github.com/m1kasaz/anypath)（MIT License）启发，与原作者无官方隶属或背书关系。

本项目遵循 **MIT License** 开源，完整版权声明与第三方说明见 [LICENSE](LICENSE) 与 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
