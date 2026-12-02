# PADM desktop

PADM is a fast, open-source download manager with a built-in browser. This
repository contains the **Windows desktop** app; the Android app lives in
[Aliz773/PADM](https://github.com/Aliz773/PADM).

The desktop app is built with WPF and .NET 10 and ships as a portable,
self-contained executable, so no .NET installation is required.

## Download

Download the latest build from the
[PADM desktop v1.1.1 release](https://github.com/Aliz773/PADM-Desktop/releases/tag/v1.1.1).
Older and newer versions are listed on the
[Releases](https://github.com/Aliz773/PADM-Desktop/releases) page.

| Build | File | Best for |
| --- | --- | --- |
| 64-bit | [`PADM-1.1.1-Windows-x64.exe`](https://github.com/Aliz773/PADM-Desktop/releases/download/v1.1.1/PADM-1.1.1-Windows-x64.exe) | Most Windows 10/11 PCs |
| 32-bit | [`PADM-1.1.1-Windows-x86.exe`](https://github.com/Aliz773/PADM-Desktop/releases/download/v1.1.1/PADM-1.1.1-Windows-x86.exe) | 32-bit Windows 10/11 installations |
| ARM64 | [`PADM-1.1.1-Windows-arm64.exe`](https://github.com/Aliz773/PADM-Desktop/releases/download/v1.1.1/PADM-1.1.1-Windows-arm64.exe) | Windows 11 on ARM (Snapdragon, Surface) |

SHA-256 checksums: [`SHA256SUMS.txt`](https://github.com/Aliz773/PADM-Desktop/releases/download/v1.1.1/SHA256SUMS.txt)

Requirements:

- Windows 10 version 1809 or newer, or Windows 11 (x64, x86 or ARM64)
- Microsoft Edge **WebView2 Runtime** (preinstalled on Windows 11; install it
  from Microsoft on Windows 10 if needed)
- No .NET runtime installation is required

> Windows 7 and Windows 8.1 are not supported by .NET 10. Use a supported
> Windows version or the Android app.

The executables are not code-signed. If SmartScreen warns, choose
**More info → Run anyway**.

## Features

- Multi-threaded, segmented downloads with pause/resume and byte-accurate recovery
- Real download queue with concurrency limits, priorities and automatic start
- Categories, search, filters, speed limits and clipboard link capture
- Built-in WebView2 browser with tabs, bookmarks, history, tab restore and Shields
  ad/tracker blocking
- Light, dark and system themes with native Mica and dark title bar support
- Persian and English UI with full RTL layout
- System tray, start with Windows, notifications and GitHub update checks
- Portable single-file Windows build for x64, x86 and ARM64

## Build

Requirements: Windows 10/11 and the .NET 10 SDK.

```powershell
dotnet build PADM.Desktop.slnx -c Release
dotnet run --project src\Padm.App\Padm.App.csproj
```

Run the smoke tests (local Kestrel server, segmented download, pause/resume and
ad-blocker checks):

```powershell
dotnet run --project tests\Padm.Smoke\Padm.Smoke.csproj
```

Publish the self-contained single-file executables:

```powershell
dotnet publish src\Padm.App\Padm.App.csproj -p:PublishProfile=win-x64
dotnet publish src\Padm.App\Padm.App.csproj -p:PublishProfile=win-x86
dotnet publish src\Padm.App\Padm.App.csproj -p:PublishProfile=win-arm64
```

The output is written to `dist\win-x64`, `dist\win-x86` and `dist\win-arm64`.

### Project layout

| Project | Purpose |
| --- | --- |
| `src/Padm.Core` | Segmented download engine, models, JSON stores, ad blocker |
| `src/Padm.App` | WPF UI, WebView2 browser, themes, localization, tray, updater |
| `tests/Padm.Smoke` | End-to-end engine and ad-blocker tests |

Application data is stored in `%LOCALAPPDATA%\PADM` (`settings.json`,
`downloads.json`, `browser.json` and the WebView2 profile).

## Screenshots

| Downloads | Browser | Settings |
| --- | --- | --- |
| ![Downloads](screenshots/windows-downloads.png) | ![Browser](screenshots/windows-browser.png) | ![Settings](screenshots/windows-settings.png) |

## Related

- Android app and source: [Aliz773/PADM](https://github.com/Aliz773/PADM)
- Linux desktop builds will be added to this repository's **PADM desktop**
  release series.

## License

MIT — see [LICENSE](LICENSE).

## Contact

- Telegram: [@TS_PETROS313](https://t.me/TS_PETROS313)
- GitHub: [Aliz773](https://github.com/Aliz773)
