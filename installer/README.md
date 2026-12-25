# AnyPath 安装包构建

安装版内置 .NET Desktop Runtime 8.0.28 x64。卸载按清单移除程序，保留设置、历史和捕获文件。

## 从仓库打包

需要 .NET 8 SDK、PowerShell 和 NSIS 3。先更新 AnyPath.csproj 中的 Version 和 FileVersion，以及 RELEASE_NOTES.md 的版本标题和内容。打包使用三段式版本号，文件版本追加 .0。

```powershell
.\installer\package.ps1 -OutputRoot .\dist\releases -Makensis 'C:\Program Files (x86)\NSIS\makensis.exe'
```

按需传入 -Dotnet 指向 SDK。只有构建免安装版时可使用 -PortableOnly，不写完整版本索引，请用单独输出目录。完整构建会校验运行时，缺少时从微软下载。NSIS 接收工程版本号和临时输出路径，不能再单独编译 nsi。

推送与项目版本号一致的 v 标签后，GitHub Actions 会构建安装包和免安装包并创建发布草稿。核对两个下载文件与同一构建生成的 SHA256SUMS.txt 后，在 GitHub 发布草稿。

## 静默安装、卸载与退出码

安装程序支持 `/S` 无人值守安装，供 winget 和部署脚本使用。静默模式下不会弹出任何需要点击的对话框；遇到问题时不改动已安装的文件，并返回下表中的退出码。

```powershell
.\AnyPath-Setup-<版本>.exe /S
.\AnyPath-Setup-<版本>.exe /S /D=D:\Tools\AnyPath
& "$env:ProgramFiles\AnyPath\Uninstall.exe" /S
```

`/D=` 必须放在最后且不加引号。不带 `/D=` 的覆盖安装沿用上次的安装目录。

| 退出码 | 含义 | 处理 |
| --- | --- | --- |
| 0 | 完成 | — |
| 1 | 用户取消 | — |
| 2 | 安装被脚本中止 | 查看安装日志 |
| 10 | AnyPath 正在运行 | 从托盘退出后重试；安装程序不会强制结束进程，以免丢失收集栏内容 |
| 11 | .NET 8 Desktop Runtime 安装失败 | 手动安装运行时后重试；静默模式下不会安装 AnyPath 文件 |
| 12 | 不是 64 位 Windows | — |
| 1618 | 另一个安装程序正在运行 | 等待后重试 |
| 3010 | 已安装，运行时需要重启才能生效 | 重启 |

已装有任意 8.x 版 .NET Desktop Runtime 时，安装程序跳过内置运行时。

NSIS 卸载程序会先把自身复制到临时目录再运行，所以直接启动 `Uninstall.exe /S` 的进程会立即返回 0。脚本需要等待卸载完成并读取退出码时，改用 `Uninstall.exe /S _?=<安装目录>`；这种方式不会删除 `Uninstall.exe` 和安装目录本身，需要另行清理。卸载只移除安装程序写入的文件，保留 `%APPDATA%\AnyPath\` 和 `%LOCALAPPDATA%\AnyPath\` 中的设置、历史与捕获文件。

## 验收与回滚

编译、自测、压缩包逐项哈希比对和安装器版本核对通过后，整套目录一次移入目标。已有同号目录会拒绝覆盖。本地新版本默认标为试用，发布另行执行。调整状态时改对应 CHANGELOG.md 首行的状态，再执行下列命令。

```powershell
.\installer\catalog.ps1 -Root .\dist\releases -Update
```

只检查时省略 -Update。若更新索引失败，先检查新目录，不要覆盖已有成品。回退软件可从以前的版本目录取包，需另行确认用户数据兼容性。
