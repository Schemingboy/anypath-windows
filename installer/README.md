# AnyPath 安装包构建

安装版内置 .NET Desktop Runtime 8.0.28 x64。卸载按清单移除程序，保留设置、历史和捕获文件。

## 从仓库打包

需要 .NET 8 SDK、PowerShell 和 NSIS 3。先更新 AnyPath.csproj 中的 Version 和 FileVersion，以及 RELEASE_NOTES.md 的版本标题和内容。打包使用三段式版本号，文件版本追加 .0。

```powershell
.\installer\package.ps1 -OutputRoot .\dist\releases -Makensis 'C:\Program Files (x86)\NSIS\makensis.exe'
```

按需传入 -Dotnet 指向 SDK。只有构建免安装版时可使用 -PortableOnly，不写完整版本索引，请用单独输出目录。完整构建会校验运行时，缺少时从微软下载。NSIS 接收工程版本号和临时输出路径，不能再单独编译 nsi。

推送与项目版本号一致的 v 标签后，GitHub Actions 会构建安装包和免安装包并创建发布草稿。核对两个下载文件与同一构建生成的 SHA256SUMS.txt 后，在 GitHub 发布草稿。

## 验收与回滚

编译、自测、压缩包逐项哈希比对和安装器版本核对通过后，整套目录一次移入目标。已有同号目录会拒绝覆盖。本地新版本默认标为试用，发布另行执行。调整状态时改对应 CHANGELOG.md 首行的状态，再执行下列命令。

```powershell
.\installer\catalog.ps1 -Root .\dist\releases -Update
```

只检查时省略 -Update。若更新索引失败，先检查新目录，不要覆盖已有成品。回退软件可从以前的版本目录取包，需另行确认用户数据兼容性。
