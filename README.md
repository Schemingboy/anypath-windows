# AnyPath for Windows

一个快捷键（默认 `Ctrl+2`），把 Windows 上任意文件、代码行号、聊天/终端选字和网页元素变成 AI 工具可直接读取的纯文本路径。

> **致谢与独立性声明**：本项目是面向 Windows 10/11 的社区独立原生移植版，灵感、本地桥接协议与卡片格式参考并兼容 macOS 原版 [m1kasaz/anypath](https://github.com/m1kasaz/anypath)（MIT License）。全部代码使用 C# / .NET 8 / WPF / Win32 / UI Automation 从零重写，不依赖 Python、Electron 或浏览器扩展，与原作者无官方隶属或背书关系。

## 特性亮点（v1.1.0）

- **单键全场景捕获（`Ctrl+2`）**：
  - **资源管理器**：Shell COM + UIA + `CF_HDROP` 三通道获取单/多选文件或当前目录路径。
  - **代码编辑器**：VS Code / Cursor / Notepad 等自动还原真实路径并定位 `#Lx` / `#Lx-Ly` 行号锚点。
  - **浏览器零扩展捕获**：选字生成 `#:~:text=` 高亮锚点；无选字时开启 UIA 悬浮元素拾取器（支持 **鼠标滚轮** / `↑↓` / `W S` 调层级、再按热键抓整页、`Esc`/右键退出、静止零闪烁、高 DPI 精准框选）。
  - **终端与聊天**：生成带 `[Heading]/[Meta]/[File]/[Link]/[Text]/[Selected]` 标签的 Markdown 上下文（绝不向终端发送 `Ctrl+C`）；支持微信/QQ 剪贴板图片落盘与文件卡片反查。
  - **本地音视频**：通过 `NtQuerySystemInformation` + `FILE_TYPE_DISK` 句柄校验解析正在播放的本地媒体真实路径。
- **高效托盘历史弹窗**：内置实时搜索、`1–9` / `Alt+1..9` 一键复制、`↑↓` + `Enter`、`Ctrl+O` 资源管理器定位、`Delete` 删除、直接拖出 `FileDrop` + 纯文本、多显示器 PerMonitorV2 DPI 定位。
- **实时本地 Web 历史面板（`http://127.0.0.1:17321/`）**：Server-Sent Events（`/api/events`）毫秒级推送、分类筛选、全文检索、`/` `↑↓` `Enter` `Space` `Del` 键盘流、详情一键复制路径或正文。
- **后台 STA 捕获引擎 + 实时深浅主题**：捕获全流程运行在独立 STA 线程，绝不卡死托盘 UI；实时响应 Windows 深色/浅色模式切换。
- **纯本地、零遥测**：无外网请求、无账号、无广告；本地 HTTP 仅绑定 `127.0.0.1`，校验 `Host` / `Origin` / `Sec-Fetch-Site`。

## 下载与安装

前往 [Releases](https://github.com/Schemingboy/anypath-windows/releases/latest) 下载：

- **`AnyPath-Setup-1.1.0.exe`**（推荐）：标准 Windows 安装向导，内置 Microsoft .NET 8 Desktop Runtime 8.0.28 x64 安装器。
  > 个人开源发行版未购买商业代码签名，SmartScreen 提示时点击「更多信息 → 仍要运行」即可，可通过同页 `SHA256SUMS.txt` 校验文件完整性。
- **`AnyPath-Portable-1.1.0.zip`**：免安装绿色版（需本机已安装 .NET 8 Desktop Runtime）。

## 从源码构建与测试

前置：Windows 10/11 x64、.NET 8 SDK。

```powershell
# 编译 Release（必须保持 PublishSingleFile=false，避免单文件宿主下 UIA 退化）
dotnet build .\AnyPath.csproj -c Release -p:SelfContained=false

# 运行 85 项功能与形式化不变量自检
dotnet run --project .\tests\AnyPath.SelfTest\AnyPath.SelfTest.csproj -c Release

# 发布框架依赖目录
dotnet publish .\AnyPath.csproj -c Release -p:SelfContained=false -p:PublishSingleFile=false -o .\dist\AnyPath-Framework
```

安装包构建步骤见 [installer/README.md](installer/README.md)。架构决策、功能映射与 26 条隐式不变量形式化验证见 `docs/`。

## 已知平台边界

- 无浏览器扩展：浏览器拾取基于 Windows UI Automation，能推导出稳定 DOM `id`/class 时给 `Selector`，其余诚实输出 `Locator`（`role=...; id=...; name=...`），不伪造 CSS/XPath 或媒体直链。
- 管理员权限隔离：UIA 仅可跨同完整性级别读取；若目标窗口以管理员身份运行，AnyPath 需同权限运行。
- 终端安全：不向终端自动发送 `Ctrl+C`，请先选中文本再按快捷键。
- 禁止 `PublishSingleFile=true`：实测单文件宿主会导致 UIA 无法读取浏览器/编辑器内部元素树。

## 开源协议

本项目采用 **MIT License**，详见 [LICENSE](LICENSE) 与 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

- Windows 原生移植与重构：Copyright (c) 2026 Schemingboy
- 上游设计参考：Copyright (c) 2026 m1kasaz（[m1kasaz/anypath](https://github.com/m1kasaz/anypath)，MIT License）
