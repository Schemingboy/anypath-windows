## AnyPath for Windows v1.1.0

基于上游 [m1kasaz/anypath](https://github.com/m1kasaz/anypath)（MIT）的 Windows 10/11 原生 C# / .NET 8 / WPF 移植版。

### 本版亮点
- **代码库精简 51%（零功能破坏）**：由 8,397 行精简至 4,117 行，消除重复扫描器/工厂/P/Invoke 死代码，全部 F1–F27 能力完整保留。
- **后台 STA 捕获引擎**：捕获全流程离开 WPF UI 线程，彻底消除托盘冻结。
- **托盘历史弹窗效率跃迁**：内置实时筛选框、`1–9` / `Alt+1..9` 一键复制、`↑↓` + `Enter`、`Ctrl+O` 定位、`Delete` 删除、外部拖放自动收起、多显示器 PerMonitorV2 DPI 定位。
- **Web 历史面板实时化**：新增 SSE（`/api/events`）实时推送与全键盘流（`/`、`↑↓`/`j`/`k`、`Enter`、`Space`、`Del`），详情支持一键复制路径/正文。
- **浏览器捕获与拾取器升级**：无 scheme 地址栏直读、拾取器钩子零阻塞、静止零闪烁、支持鼠标滚轮调层级、高 DPI 精准框选。
- **实时深浅主题跟随** + **26 条隐式不变量审计与 22 组反例修复**（含 `Ctrl+F` 快捷键解析越界、上下文上下颠倒、命名管道句柄死锁、UTF-8 HTTP 字节分帧错位、NSIS 卸载保留个人数据跳行修复等），通过 85 项自动化自检。

### 下载说明
- **`AnyPath-Setup-1.1.0.exe`**（推荐）：标准安装向导，内置 Microsoft .NET 8 Desktop Runtime 8.0.28 x64。
- **`AnyPath-Portable-1.1.0.zip`**：免安装绿色版（需本机已安装 .NET 8 Desktop Runtime）。
- **`SHA256SUMS.txt`**：发布产物校验值。

> 协议：MIT License（保留原项目 `m1kasaz` 版权声明及本 Windows 移植版 `Schemingboy` 版权声明，见 `LICENSE` 与 `THIRD_PARTY_NOTICES.md`）。
