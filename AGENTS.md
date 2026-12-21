# AGENTS.md

Native Windows 10/11 (.NET 8 + WPF) port of AnyPath (`Schemingboy/anypath-windows`). Copies plain-text file paths, editor line anchors, web elements, and local context cards for AI tools without browser extensions or cloud services.

## Commands

Requires Windows 10/11 x64 and the .NET 8 SDK (`dotnet`).

- **Build (Release):** `dotnet build .\AnyPath.csproj -c Release -p:SelfContained=false`
- **Self-test:** `dotnet run --project .\tests\AnyPath.SelfTest\AnyPath.SelfTest.csproj -c Release`
- **Publish runnable folder:** `dotnet publish .\AnyPath.csproj -c Release -p:SelfContained=false -p:PublishSingleFile=false -o .\dist\AnyPath-Framework`
- **Package release (portable + NSIS setup):** `.\installer\package.ps1 -OutputRoot .\dist\releases -Makensis "<path-to-makensis.exe>"` (use `-PortableOnly` to skip NSIS)
- **UI preview (isolated mock data):** `.\dist\AnyPath-Framework\AnyPath.exe --preview` (optional flags: `--history`, `--settings`, `--dark`, `--separate`, `--center`, `--history --blur`)

## Layout

- `Core/` — config (`AppConfig`), shortcuts (`HotkeyManager`, `Shortcut`), Win32 clipboard (`ClipboardService`), history (`HistoryStore`), shelf (`ContextShelf`), path & snapshot helpers.
- `Capture/` — foreground window router (`CaptureCoordinator`) and per-app capture providers (Explorer, Editor, Browser, Chat, Media, UIA helpers).
- `UI/` — tray icon, history popup, context shelf, choice confirmation, settings, and toast windows.
- `Web/` — loopback-only (`127.0.0.1:17321`) local HTTP server and HTML history panel.
- `Interop/` — Win32 P/Invoke definitions.
- `installer/` — NSIS script, runtime prep, packaging (`package.ps1`), and release catalog generator (`catalog.ps1`).
- `tests/AnyPath.SelfTest/` — automated self-test suite.

## Hard Rules

- **Never enable `PublishSingleFile` (`PublishSingleFile=false` always).** Under single-file hosting, Windows UI Automation silently degrades to top-level windows only and returns 0 nodes for browser trees.
- **Never call `TextPatternRange.GetText` on Chromium or RichEdit providers.** Some providers raise uncatchable `AccessViolationException`. Keep all `TextPattern` reads guarded inside `Capture/UiAutomationUtil.cs` and use clipboard capture for browsers/RichEdit.
- **Use Win32 clipboard APIs first** (`CF_UNICODETEXT` / `CF_HDROP` / HTML Format); avoid WPF rich clipboard reads that leave OLE locks (`CLIPBRD_E_CANT_OPEN`).
- **Always wrap UIA calls with timeouts** (`UiAutomationUtil.WithTimeout`); never block the tray UI thread synchronously.
- **Never auto-send `Ctrl+C` in terminal windows** to avoid interrupting running commands.
- **100% local only:** bind local HTTP strictly to `127.0.0.1`, never make telemetry/network calls, and never fabricate DOM/media attributes that UIA cannot verify.
- **Release notes contract:** `installer/package.ps1` and `.github/workflows/release.yml` read `RELEASE_NOTES.md` and require line 1 to match `## AnyPath for Windows v<Version>`. Keep `RELEASE_NOTES.md` aligned with `AnyPath.csproj` `<Version>` and record public release history in `CHANGELOG.md`.

## Documentation Boundary

- Keep `README.md` concise and user-focused; move detailed guides to `docs/USAGE.md` and developer rules here.
- Never commit personal machine paths, local workspace notes, or private AI preferences; place machine-local agent notes in `CLAUDE.local.md` or `.local/` (both gitignored).
