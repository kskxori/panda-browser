# Panda Browser for Windows (C# / .NET 8 / WPF + WebView2)

Windows port of [kskxori/panda-browser](https://github.com/kskxori/panda-browser) `v2.02.00`, rewritten from Zig + C++20 + GTK3 + WebKitGTK 4.1 into a lightweight Windows desktop application using **C# (.NET 8)**, **WPF**, and **Microsoft Edge WebView2**.

## Requirements

- Windows 10 or Windows 11 (x64 or ARM64)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Microsoft Edge WebView2 Evergreen Runtime (pre-installed on Windows 11 and most Windows 10 PCs)

## Quick Start

1. Extract this folder into your `panda-browser-windows` directory (e.g. `C:\Projects\panda-browser-windows`).
2. Open a terminal in the folder and run:

```powershell
dotnet restore
dotnet run --project src\PandaBrowser\PandaBrowser.csproj
```

Or open `PandaBrowser.sln` in Visual Studio 2022 and press **F5**.

## Folder Structure

```text
panda-browser-windows/
├── PandaBrowser.sln
├── package-release.ps1
├── .gitignore
├── README.md
├── installer-web/
│   └── index.html                    # Cloudflare Pages / R2 download landing page
└── src/
    ├── PandaBrowser/                 # Main browser (.NET 8 + WPF + WebView2)
    └── PandaBrowser.Installer/       # Guided setup wizard (PandaBrowserSetup.exe)
```

## Build Cloudflare Release ZIP

```powershell
.\package-release.ps1 -Version "2.02.00" -Runtime "win-x64"
```

Upload the generated `panda-browser-windows-v2.02.00.zip` to **Cloudflare R2** (or Cloudflare Pages), paste the public URL and printed SHA-256 hash into `CONFIG` inside `installer-web/index.html`, and deploy `installer-web/` to Cloudflare Pages.

## Publish a Lightweight Release Build

```powershell
dotnet publish src\PandaBrowser\PandaBrowser.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

Because WebView2 uses the OS-shared Evergreen runtime, the published binary stays small and avoids bundling a separate Chromium copy.

## CLI Flags (ported from `src/main.zig`)

| Command | Behavior |
| --- | --- |
| `PandaBrowser.exe` | Opens GUI (restores session or `panda://home`) |
| `PandaBrowser.exe <url>` | Opens GUI directly at the given URL |
| `PandaBrowser.exe --private [url]` | Opens an ephemeral Private window (zero disk writes) |
| `PandaBrowser.exe --headless <url-or-html>` | Runs the managed HTML scanner and prints title/text/link/script stats |
| `PandaBrowser.exe --cdp [port]` | Starts the loopback CDP discovery endpoint (default port `9222`) |
| `PandaBrowser.exe --version` | Prints `panda-browser 2.02.00-windows` |
| `PandaBrowser.exe --help` | Prints build and usage info |

## Profile & Linux Compatibility

Data is stored under `%APPDATA%\PandaBrowser\` (config, bookmarks, history, session, site prefs, encrypted vault) and `%LOCALAPPDATA%\PandaBrowser\` (WebView2 cache and user data).

The TSV schemas (`bookmarks.tsv`, `history.tsv`, `session.tsv`, `site_prefs.tsv`, `passwords_never.txt`), `config.ini`, and HMAC-SHA256-CTR password vault (`passwords.dat` + `.vault.key`) match the Linux version directly. You can also drop custom `user.css` and `user.js` files into `%APPDATA%\PandaBrowser\`.

## Keyboard Shortcuts

- `Ctrl+T` New tab · `Ctrl+W` Close tab · `Ctrl+Shift+T` Reopen closed tab
- `Ctrl+L` / `Ctrl+K` Focus address bar · `Ctrl+F` Find in page
- `Ctrl+R` / `F5` Reload · `Ctrl+Shift+R` Hard reload · `Ctrl+P` Print / Save as PDF
- `Ctrl+D` Bookmark current page · `Ctrl+H` History · `Ctrl+Shift+O` Bookmarks
- `Ctrl+Shift+K` Saved Passwords · `Ctrl+Shift+P` Command Palette
- `Ctrl+Shift+B` Toggle Ad & Tracker Shield · `Ctrl+Shift+N` New Private window
- `Ctrl+Shift+S` Sleep all background tabs · `Ctrl+M` Toggle Reader Mode
- `Ctrl+,` Preferences · `Ctrl++` / `Ctrl+-` / `Ctrl+0` Per-site Zoom
- `Alt+Left` / `Alt+Right` or Mouse Side Buttons (X1/X2) Back / Forward
- `Ctrl+Tab` / `Ctrl+Shift+Tab` Switch tabs · `F12` DevTools
