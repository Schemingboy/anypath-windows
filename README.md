<div align="center">
  <img src="Assets/anypath-256.png" alt="AnyPath Logo" width="72" height="72" />
  <h1>AnyPath for Windows</h1>
  <p>
    <strong>让 AI 和你看向同一处。</strong><br/>
    You and AI, on the same page.
  </p>
  <p>
    一键把本机文件、代码行号、网页元素与对话片段转成干净路径或上下文卡片，直接粘贴给本地 AI 工具。
  </p>
  <p>
    <img src="https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-0078D6?logo=windows&logoColor=white" alt="Windows 10/11 x64" />
    <img src="https://img.shields.io/badge/Zero_Extension-Standalone_App-10b981" alt="Zero Extension" />
    <img src="https://img.shields.io/badge/100%25_Local-No_Cloud-0284c7" alt="100% Local" />
    <img src="https://img.shields.io/badge/License-MIT-blue" alt="MIT License" />
  </p>
  <p>
    <a href="#下载与安装">下载安装</a> ·
    <a href="#核心用法">核心用法</a> ·
    <a href="docs/USAGE.md">详细使用指南</a> ·
    <a href="#隐私与边界">隐私与边界</a> ·
    <a href="CHANGELOG.md">更新日志</a>
  </p>
</div>

---

## 为什么需要 AnyPath？

把本地内容喂给 Claude Code、Cursor、Codex 等本地 AI 工具时，系统自带的复制粘贴经常帮倒忙：

| 常见场景 | 普通 `Ctrl+C → Ctrl+V` | 按一下 `Alt + 2` |
| --- | --- | --- |
| **大视频 / 文件夹 / 多选文件** | 粘贴成文件对象，触发上传限制或报错 | 直接得到干净的纯文本绝对路径（多选自动按行排列） |
| **编辑器里的代码片段** | 只贴了零散几行，AI 不知道在哪个文件、第几行 | 自动附带真实路径与行号，如 `app.py#L24-L38` |
| **网页报错 / 页面组件** | 需要截图、贴链接或装各种浏览器插件 | 零浏览器扩展，直接拾取页面元素或保存选区上下文 |
| **聊天软件 / 终端 / 播放器** | 断章取义，或拿不到真实文件位置 | 自动保存本地 Markdown / 图片卡片，或反查原文件路径 |

---

## 下载与安装

前往 [**Releases**](https://github.com/Schemingboy/anypath-windows/releases/latest) 下载最新版本：

- **安装版（推荐）**：`AnyPath-Setup-版本号.exe` — 内置 .NET 8 桌面运行时，安装后从开始菜单启动。
- **免安装版**：`AnyPath-Portable-版本号.zip` — 解压即用（需本机已安装 .NET 8 Desktop Runtime x64）。

> 安装包未做商业代码签名。如遇 SmartScreen 提示，请确认来自本仓库，并对照发布页的 `SHA256SUMS.txt` 校验文件。

---

## 核心用法

AnyPath 常驻系统托盘，所有快捷键均可在设置中自定义：

- **单次捕获（`Alt + 2`，兼容旧版 `Ctrl + 2`）**：自动识别当前前台窗口——支持资源管理器、主流编辑器与文档（VS Code、Cursor、Windsurf、记事本、Office）、Obsidian、主流浏览器（Edge、Chrome、Brave、Firefox、Arc）、微信/QQ、终端及 VLC/PotPlayer。浏览器未选中文字时，自动进入可视化悬浮元素拾取模式。
- **上下文收集栏（`Alt + 3`）**：连续收集文件、代码与网页多份材料，支持调整顺序、实时预览和「仅路径」模式，按 `Ctrl + Enter` 一次合并粘贴给 AI。
- **托盘历史与网页面板（`Alt + E`）**：即时搜索、按分类筛选、数字键 `1–9` 重复制，或直接把条目拖进聊天框与终端；也可从托盘打开内置网页历史面板（`http://127.0.0.1:17321/`）回看长记录。
- **跨应用选区引用与图文试用**：支持在 Obsidian 与 Chrome 中保存可按需回读上下文的选区引用，并可在托盘按需开启「图文试用 · 10 分钟」（`Alt + 5`）连同局部截图一起捕获。

完整场景说明、快捷键一览、Obsidian / Chrome 实时核验与双栏操作技巧，见 [**docs/USAGE.md**](docs/USAGE.md)。

---

## 隐私与边界

- **100% 本地运行**：无账号、无广告、无联网请求、无任何遥测；配置保存于 `%APPDATA%\AnyPath\`，历史与捕获卡片保存于 `%LOCALAPPDATA%\AnyPath\`。
- **面向本地 AI 工具**：粘贴路径后需由具备本机文件读取权限的 AI 工具打开；纯网页聊天请直接粘贴正文或上传文件。
- **按需截屏**：普通选文不截屏；仅在手动开启「图文试用」并按下 `Alt + 5` 时保存目标区域 PNG。
- **系统边界**：终端内不自动模拟 `Ctrl+C`（请先选中文字再按快捷键）；读取管理员权限窗口时，AnyPath 需同样以管理员身份运行；个别关闭无障碍树的网页将自动退回保存页面链接与标题，不伪造定位信息。

---

<details>
<summary><strong>从源码构建（开发者）</strong></summary>

环境要求：Windows 10/11 x64、[.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)。

```powershell
# 编译 Release（保持目录发布形态，不要开启 PublishSingleFile）
dotnet build .\AnyPath.csproj -c Release -p:SelfContained=false

# 运行自动化自测
dotnet run --project .\tests\AnyPath.SelfTest\AnyPath.SelfTest.csproj -c Release

# 发布可运行目录
dotnet publish .\AnyPath.csproj -c Release -p:SelfContained=false -p:PublishSingleFile=false -o .\dist\AnyPath-Framework
```

安装包构建步骤见 [installer/README.md](installer/README.md)；给 Coding Agent 与贡献者的项目红线、模块布局与 `--preview` 调试参数见 [AGENTS.md](AGENTS.md)。

</details>

---

## 致谢与协议

本项目是面向 Windows 用户的**社区独立原生移植版**，产品思路与交互体验深受 macOS 原版 [**m1kasaz/anypath**](https://github.com/m1kasaz/anypath)（MIT License）启发，与原作者无官方隶属或背书关系。

遵循 **MIT License** 开源，完整版权声明与第三方说明见 [LICENSE](LICENSE) 与 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
