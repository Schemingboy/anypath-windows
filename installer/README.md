# AnyPath Windows 安装包构建说明

`AnyPath.nsi` 生成单文件 Windows 安装向导 `AnyPath-Setup-1.1.0.exe`，内置 `Microsoft .NET 8 Desktop Runtime 8.0.28 x64` 安装器，安装完成后自动注册开始菜单、桌面快捷方式与系统卸载项。

## 构建步骤

前置：.NET 8 SDK + NSIS 3.x (`makensis.exe`)。在仓库根目录执行：

```powershell
# 1. 下载并校验 .NET 8 Desktop Runtime 8.0.28 安装器到 installer\payload\
.\installer\prepare.ps1

# 2. 以框架依赖目录形态发布（禁止开启 PublishSingleFile，见主 README）
dotnet publish .\AnyPath.csproj -c Release -p:SelfContained=false -p:PublishSingleFile=false -o .\dist\AnyPath-Framework
Copy-Item -Force .\LICENSE, .\THIRD_PARTY_NOTICES.md .\dist\AnyPath-Framework\

# 3. 编译 NSIS 安装包
makensis .\installer\AnyPath.nsi
```
