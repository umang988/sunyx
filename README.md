<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="brand/logo/sunyx-logo-on-dark.svg">
    <img src="brand/logo/sunyx-logo-on-light.svg" alt="Sunyx" width="320">
  </picture>
</p>

<p align="center">One window to watch, tune and look after a Lenovo Legion laptop.</p>

---

Sunyx is a Windows app for the **Lenovo Legion Pro 7 16IAX10H**. It puts system monitoring, power modes, cleanup, startup apps, services, network, devices, keyboard lighting, clipboard history, text shortcuts, a password vault and a game overlay in one place.

It is a C# / .NET 10 WPF app. Its pages are HTML, CSS and JavaScript, built into the exe and shown with WebView2. The game overlay is a separate small exe, which Sunyx also carries inside itself.

> [!IMPORTANT]
> **Made for one laptop.** The firmware switches, fan and temperature readings and keyboard lighting use this model's own hardware: Lenovo's WMI classes and the keyboard's ITE RGB controller. On another PC those parts stay empty or fail. Everything else uses standard Windows features.

> [!WARNING]
> **Its buttons really change your system.** Ending processes, stopping services, cleaning files, uninstalling apps and removing driver packages all happen for real. Each item is tagged before you act on it. Sunyx always refuses changes that could stop Windows from starting, signing in or protecting itself, and asks you to confirm the sensitive ones.

## What it does

| Page | What you get |
|---|---|
| **Dashboard** | Live processor load (per core), memory, GPU, temperatures, fans, battery, drives and network, around a 3D model of the laptop |
| **Power & performance** | Power plans, the Windows power mode, the Legion fan mode, brightness, screen and sleep timers, battery health and the battery report, and the firmware switches: Windows key, touchpad, display overdrive, GPU mode and G-SYNC |
| **Game overlay** | A click-through panel on top of games: FPS, 1% low and frame time, GPU and CPU load and temperature, memory, video memory, GPU power, fan speed and a clock. FPS comes from Windows' own frame events, so nothing is injected into the game and anti-cheat has nothing to object to. |
| **Processes** | What is running and what it costs, with the option to end it |
| **Startup apps** | Turn programs that start with Windows on or off |
| **Storage & cleanup** | Junk scan and clean, folder sizes and large files |
| **Network** | A 3D view of laptop, router and internet, plus live traffic, connections, ping and a DNS flush |
| **Connected devices** | What is plugged in, including the headphone jack, and the mouse, touchpad and keyboard settings |
| **Keyboard lighting** | The keyboard's RGB lighting: pick keys and light bars on a 3D model of the keyboard, group them into effect layers and save them to any of the six profiles the keyboard stores |
| **Clipboard** | Clipboard history, encrypted on disk. Anything a password manager marks as private is skipped. |
| **Text shortcuts** | Type a short abbreviation in any app and it is replaced with the full text |
| **Apps & updates** | Installed apps, uninstalling them, and updates through winget |
| **Services** | Windows services: start, stop or restart them, and change how they start |
| **Passwords** | A password vault for logins and private notes, which can also fill logins into other apps and websites. It is one file encrypted with AES-256-GCM, with a key made from your master password by scrypt at 128 MB. |
| **System info** | Hardware and Windows details |
| **Tools & maintenance** | Windows' own tools and maintenance commands, a check-up with quick fixes, removing preinstalled apps, privacy and Windows tweaks, and tools for crashes, wake sources, saved Wi-Fi networks and old drivers |
| **Settings** | Start with Windows, start hidden in the tray, keep running in the tray when the window is closed, and battery alerts: a low-battery warning and a reminder to unplug |

With "keep running in the tray" on, closing the window only hides it. Quit Sunyx from its tray icon.

## Requirements

- Windows 11, x64
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0): the exe is framework-dependent
- Microsoft Edge WebView2 Runtime, which comes with Windows 11
- Administrator rights for some features: the Legion firmware switches, the overlay's FPS counter and the tools that change Windows. Sunyx starts as a standard user and has a **Restart as admin** button.

## Build

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). `build.cmd` looks for it in `%LOCALAPPDATA%\Microsoft\dotnet` first, then on `PATH`.

```bat
native\build.cmd
```

It does three things:

1. It builds the game overlay (`overlay\bin\LegionOverlay.exe`) with the C# compiler that ships with Windows, so the overlay needs nothing else installed.
2. It publishes the app as one exe, `native\publish\LegionHub.exe`, with the pages and the overlay built in.
3. It copies that exe to your desktop as **`Sunyx.exe`**. If Sunyx is running, the running exe is moved aside first, so the build still works. Quit Sunyx from the tray and open it again to get the new build.

Add any argument (`native\build.cmd q`) to skip the pause at the end.

## Project layout

| Folder | What it holds |
|---|---|
| [`native/`](native) | The app. `Api/` answers the pages: `lh.call(name, args)` in the page reaches `Api.Call`. `Core/` holds paths, settings, autostart, the tray and the crypto; `Hw/` holds WMI, the GPU, the Legion firmware and the live readings; `Web/` serves the pages from inside the exe. |
| [`renderer/`](renderer) | The pages: HTML, CSS and JavaScript, including the CSS-3D views (dashboard laptop, power deck, network bench, devices desk, lighting studio). They are served at `https://legionhub.local/`, and `native/Web/bridge.js` gives them `window.lh`. |
| [`overlay/`](overlay) | `LegionOverlay.cs`, the game overlay. It is written in C# 5 so that Windows' own compiler can build it. |
| [`brand/`](brand) | The Sunyx brand kit: logo, mark, app icon, colours and font, and the `BrandKit.cs` that draws them. See its [README](brand/README.md). |

## Your data

Everything stays on the laptop, in `%APPDATA%\Legion Hub`:

| File | What it is |
|---|---|
| `settings.json` | The app's settings |
| `vault.json` | The password vault, encrypted with your master password |
| `text-tools.bin`, `clips/` | Text shortcuts and clipboard history, encrypted with a key that Windows protects for your account only |
| `Local State` | That key. **Do not delete it**, or the clipboard history and text shortcuts can no longer be opened. |

The page engine's cache is in `%LOCALAPPDATA%\LegionHub\WebView2`.

## Why some names say Legion Hub

The app was called **Legion Hub** until December 2026. These still use the old name on purpose, so that existing data and settings carry over:

- the data folder `%APPDATA%\Legion Hub` and the cache folder `%LOCALAPPDATA%\LegionHub`;
- the project, assembly and namespace `LegionHub`, so the build makes `LegionHub.exe`;
- the overlay's `LegionOverlay.exe`, and the vault backup extension `.lhvault`.

Where "Legion" appears in the hardware views, it is the laptop's brand, not the app's.

## Testing

These command-line options are for testing. Point them at a scratch folder, never at your real data folder.

| Option | What it does |
|---|---|
| `--profile <dir>` | Uses `<dir>` as the data folder. It also skips the single-instance lock, so a test copy can run next to your own. |
| `--shots <dir>` | Renders the pages off-screen to PNG files, plus `stats.txt`. Options: `--pages a,b`, `--wait ms`, `--warm ms`, `--width px`, `--eval @file.js`. |
| `--selftest --profile <dir>` | Checks the crypto and the data formats against scratch files |
| `--devtools` | Enables F12 |
| `--hidden` | Starts in the tray if "start hidden in the tray" is on. Start with Windows uses this. |

Screenshot and self-test runs never start the keyboard hook or the clipboard watcher. Because the backend changes the system for real, tests should fake the answers to destructive calls in an `--eval` script rather than run them.
