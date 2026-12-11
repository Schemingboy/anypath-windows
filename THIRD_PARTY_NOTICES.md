# Third-Party Notices

This project includes references to or redistributable installers from the following third-party software:

## 1. AnyPath (macOS Original)

- **Repository**: https://github.com/m1kasaz/anypath
- **Reference Commit**: `623d3b416a115e8e3571e81d10db4fd00de61641`
- **License**: MIT License
- **Copyright**: Copyright (c) 2026 m1kasaz
- **Relationship**: AnyPath for Windows is an independent, community-maintained Windows native port written from scratch in C# / .NET 8 / WPF. Its core workflow, local HTTP bridge schema, Markdown capture card format, and history panel design are inspired by and kept compatible with `m1kasaz/anypath`. This project is not officially affiliated with or endorsed by the original author.

## 2. Microsoft .NET 8 Desktop Runtime (Bundled in Setup Installer Only)

- **Component**: `windowsdesktop-runtime-8.0.28-win-x64.exe`
- **Publisher**: Microsoft Corporation
- **License**: Microsoft Software License Terms — Microsoft .NET Library / .NET Runtime Redistributable (https://dotnet.microsoft.com/en-us/dotnet_library_license.htm)
- **Notes**: The runtime installer binary is **not** committed to this Git repository; it is downloaded from Microsoft's official distribution CDN with SHA-256 verification during installer packaging (`installer/prepare.ps1`) and bundled inside the release `AnyPath-Setup-*.exe` installer for user convenience.
