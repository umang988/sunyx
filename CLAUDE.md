# Sunyx

A laptop manager for this Lenovo Legion Pro 7 16IAX10H. It covers monitoring, power modes, cleanup, startup apps, services, network, devices, keyboard lighting, clipboard history, text shortcuts, a password vault and a game overlay. It is **one app**: a C# / .NET 10 WPF window that hosts WebView2.

## Named Sunyx (renamed from Legion Hub on 2026-12-06)

The app was called Legion Hub until 2026-12-06. The user chose the name **Sunyx** and the power-button logo kept in `brand/`.

- Everything the user sees says Sunyx: the window and tray, the pages, the exe (`Desktop\Sunyx.exe`), its file details, the overlay's tray tip and messages.
- These keep the old name **on purpose**, so data and settings carry over. Don't rename them:
  - the data folder `%APPDATA%\Legion Hub` and the cache `%LOCALAPPDATA%\LegionHub\WebView2`;
  - the project, assembly and namespace `LegionHub` (so `native\publish\LegionHub.exe`), the mutex `Local\LegionHub.Native`, and the `legionhub.local` page host;
  - the overlay's `LegionOverlay.exe`, its scheduled task, folders and mutex, and the vault backup extension `.lhvault`.
- "Legion" in the hardware views (the lid wordmark, the logo key, firmware names) is the laptop's, not the app's.
- On start, `Autostart.Migrate()` moves a start-with-Windows entry named `Legion Hub` to `Sunyx`.

## The Electron app is gone (removed 2026-12-06)

Legion Hub started as an Electron app. On 2026-12-05 and 06 it was ported to `native/`. On 2026-12-06 the user asked for the Electron app to be deleted so that changes are made in one place only. These were removed:

- the source: `main.js`, `preload.js`, `src/*.js`, `package.json`, `package-lock.json`, `rebuild.cmd`, `build/`, `Legion Hub.lnk` and `overlay/mkicon.js`;
- the build output: `node_modules/` and `dist/`;
- the Electron `Legion Hub.exe` on the desktop.

The removed Electron source was never in git: it is only in the Recycle Bin.

## Git

Since 2026-12-06 the project is a git repo, pushed to https://github.com/umang988/sunyx (branch `main`). `.gitignore` keeps the build output (`native/bin`, `obj`, `publish`, `overlay/bin`) out of it.

- Don't recreate Electron files, run `npm`, or look for `src/`, `main.js` or `rebuild.cmd`. Nothing in the build uses Node.
- Comments in `native/` that cite `src/*.js` or "the Electron app" are history only: the C# is now the only backend.
- `Legion Hub (new).exe` was the native app's temporary name while both apps existed. It was then `Legion Hub.exe`, and is now `Sunyx.exe`: the build moves either old name off the desktop.

## Layout

| Folder | What it is |
|---|---|
| `native/` | The app. `Api/*.cs` answers the page: `lh.call(name, args)` reaches `Api.Call`. `Core/` holds paths, settings, autostart and the crypto (`SafeStorage.cs`, `Scrypt.cs`), `Hw/` holds WMI and the Windows tools, and `Web/Host.cs` serves the page. |
| `renderer/` | The UI: HTML, CSS and JS, including the CSS-3D views (dashboard laptop, power deck, network bench, devices desk, lighting studio). It is **built into the exe** and served at `https://legionhub.local/`. `native/Web/bridge.js` gives it `window.lh`. |
| `overlay/` | `LegionOverlay.cs`, the game overlay. It is a separate small exe, compiled with Windows' own `csc.exe` and built into the app. |
| `brand/` | The Sunyx brand kit: logo, mark, app icon, colours, font and the `BrandKit.cs` that draws them (see its README). `native/Assets/app.ico` and `renderer/logo.png` are copied from `brand/app-icon/`. |

## Build

- `native\build.cmd` (add `q` to skip the pause). From the PowerShell tool: `& cmd.exe /c '"c:\@projects\legion\native\build.cmd" q'`.
  - It builds the overlay, publishes the app and copies it to **`Desktop\Sunyx.exe`**.
  - This works while the user's copy is running: the running exe is moved aside to `%TEMP%`.
- The .NET SDK is at `%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe`. It is not on PATH.
- The user runs the desktop exe. After any change in `native/`, `renderer/` or `overlay/`, rebuild, then tell them to quit from the tray icon and reopen. **Never close their running copy yourself.**
- Other Claude sessions may be editing this folder at the same time. Before building, check that no other build is running and that the pages still render (a `--shots` run), because the build ships whatever is saved.

## Data: never lose it

- The data folder is `%APPDATA%\Legion Hub`, the folder the Electron app used. It keeps that name after the rename to Sunyx. It holds `settings.json`, `vault.json` (the password vault), `text-tools.bin` and `clips/`.
- **`Local State` in that folder holds the key that decrypts `text-tools.bin` and `clips/`.** Never delete it, even though Electron created it. The other Chromium-style folders there (Cache, GPUCache and so on) are leftovers and harmless.
- The page engine's own cache is in `%LOCALAPPDATA%\LegionHub\WebView2`.
- Never point `--profile` or `--selftest` at the real data folder: tests use a scratch folder.

## Testing

- `--profile <scratch dir>`: own data folder. It also skips the single-instance lock, so a test copy can run next to the user's.
- `--shots <dir> [--pages a,b] [--wait ms] [--warm ms] [--width px] [--eval @file.js]`: renders the pages off-screen to PNG files, plus `stats.txt`. Launch it with `Start-Process -PassThru` and `WaitForExit`.
- `--selftest --profile <dir>`: checks the crypto and data formats against scratch files.
- `--devtools`: enables F12. `--hidden`: used by start-with-Windows; the app then stays in the tray if the "start minimized" setting is on.
- Shots and selftest never start the keyboard hook or the clipboard watcher.
- **The backend really ends processes, stops services, deletes files and uninstalls apps.**
  - Never call those handlers on real system targets in a test. Fake the answers in an `--eval` script instead: replace `chrome.webview.postMessage` and answer with `chrome.webview.dispatchEvent(new MessageEvent('message', {data:{id, ok:true, data}}))`.
  - Never type into or read the user's real windows or clipboard.
  - Overlay tests set `LEGION_OVERLAY_DIR` to a scratch folder.
