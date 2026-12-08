<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="brand/logo/sunyx-logo-on-dark.svg">
    <img src="brand/logo/sunyx-logo-on-light.svg" alt="Sunyx" width="320">
  </picture>
</p>

<p align="center">One window to watch, tune and look after a Lenovo Legion laptop.</p>

<p align="center">
  <img src="docs/screenshots/dashboard.png" alt="The Sunyx dashboard: a 3D model of the laptop whose screen shows live processor, graphics, memory and battery load, with the processor, memory and graphics cards below" width="900">
</p>

---

Sunyx is a Windows app for the **Lenovo Legion Pro 7 16IAX10H**. It puts system monitoring, power modes, cleanup, startup apps, services, network, devices, keyboard lighting, clipboard history, text shortcuts, a password vault, a game overlay and remote control from a phone in one place.

It is a C# / .NET 10 WPF app. Its pages are HTML, CSS and JavaScript, built into the exe and shown with WebView2. The game overlay and Sunyx Remote, the service a phone connects to, are separate small exes, which Sunyx carries inside itself.

> [!IMPORTANT]
> **Made for one laptop.** The firmware switches, fan and temperature readings and keyboard lighting use this model's own hardware: Lenovo's WMI classes and the keyboard's ITE RGB controller. On another PC those parts stay empty or fail. Everything else uses standard Windows features.

> [!WARNING]
> **Its buttons really change your system.** Ending processes, stopping services, cleaning files, uninstalling apps and removing driver packages all happen for real. Each item is tagged before you act on it. Sunyx always refuses changes that could stop Windows from starting, signing in or protecting itself, and asks you to confirm the sensitive ones.

## A look around

<table>
  <tr>
    <td width="50%" valign="top">
      <img src="docs/screenshots/power.png" alt="Power and performance: a 3D deck with the charger, battery, session keys, the thermal mode and Windows power mode sliders, and the fans with CPU and GPU temperatures">
      <p><b>Power & performance</b><br>Thermal mode, Windows power mode, brightness, fans and the session keys, all on one deck.</p>
    </td>
    <td width="50%" valign="top">
      <img src="docs/screenshots/lighting.png" alt="Keyboard lighting: a 3D keyboard lit in a spiral rainbow, with profile buttons, key groups and effect layers">
      <p><b>Keyboard lighting</b><br>Pick keys and light bars, layer effects, and save them to the keyboard's six profiles.</p>
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <img src="docs/screenshots/devices.png" alt="Connected devices: the laptop on a desk with a mouse, controller, phones, earbuds and a speaker around it, each labelled">
      <p><b>Connected devices</b><br>Everything plugged in or paired, placed around the laptop, with its settings a click away.</p>
    </td>
    <td width="50%" valign="top">
      <img src="docs/screenshots/network.png" alt="Network: the laptop, the router and the internet on a bench, with Wi-Fi arcs between them and live download and upload speeds">
      <p><b>Network</b><br>Laptop, router and internet on a bench, with live traffic, the Wi-Fi link and ping.</p>
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <img src="docs/screenshots/tools.png" alt="Tools and maintenance: a check-up with modules for restore point, protection, Windows Update, stability, drive space, preinstalled apps, privacy and the driver store, wired to the laptop">
      <p><b>Tools & maintenance</b><br>An eight-point check-up, plus debloat, privacy, tweaks, repair, diagnostics and drivers.</p>
    </td>
    <td width="50%" valign="top">
      <img src="docs/screenshots/overlay.png" alt="Game overlay: the overlay's settings next to a preview of the panel showing FPS, 1% low, GPU, video memory, CPU and memory">
      <p><b>Game overlay</b><br>FPS, frame times, temperatures and load over your games, without touching the game itself.</p>
    </td>
  </tr>
</table>

<sub>The screenshots show sample values in place of personal details (the PC name, network addresses and device names) and of some readings.</sub>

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
| **Remote control** | Use the laptop from an Android phone: its screen, the thermal and power modes, brightness, volume and the power buttons, and waking it up. This page installs Sunyx Remote, pairs phones and checks that the laptop can be woken. See [Remote control from a phone](#remote-control-from-a-phone). |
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

## Remote control from a phone

Remote control has three parts:

- **Sunyx Remote** (`SunyxRemote.exe`), a Windows service that the **Remote control** page installs, turns on and off, and removes. It runs as SYSTEM, so the phone also works at the sign-in and lock screens.
- **The Sunyx Remote app** for Android 11 or later. Once the service is on, a phone's browser can download it from `https://<laptop>:47860/app.apk`.
- **The Remote control page** in Sunyx, which pairs phones, lists them, forgets them and checks the laptop's wake-up settings.

To pair a phone, tap **Search this Wi-Fi** in the app, then **Pair** next to the laptop, and type the six-digit code that the Remote control page shows. **By address** adds a laptop the search cannot find, for example by its Tailscale name to reach it from anywhere. The same page also works in a phone's browser at `https://<laptop>:47860/`, after you accept the certificate warning.

The phone app has three parts:

- **Screen:** the laptop's screen, always in landscape.
  - In touch mode a tap clicks where you tap, holding right-clicks or drags, two fingers scroll and a pinch zooms. In trackpad mode the phone works as a touchpad for the laptop's pointer.
  - The phone's keyboard types into the laptop. It covers the picture without shrinking it.
  - A row of special keys covers Esc, Ctrl, Alt, Win, Alt+Tab, Task Manager and the like.
  - A button at the edge folds the toolbar and keys away.
  - You can choose the picture quality and, with more than one display, which one to show.
- **Controls:** live readings, the Legion thermal mode, the Windows power mode, brightness, volume and media keys, and lock, screen off, sleep, hibernate, restart, shut down and sign out. The last four ask first.
- **Wake:** a wake-on-LAN packet that starts the laptop from sleep. To start it from shut down, the laptop needs a network cable and its charger plugged in. The Remote control page checks the network card's wake-up settings, and can turn off Fast Startup, which on many laptops leaves the network card too deeply asleep to wake.

> [!CAUTION]
> **A paired phone can use the laptop as if it were sitting at it**, sign-in screen included. Pair only your own phones, and forget a lost one on the Remote control page: its connection ends at once.

How it is kept safe:

- **Pairing:** pairing needs Sunyx running as administrator. A code lasts five minutes. Five wrong tries end the code, and repeated failures stop all pairing for ten minutes.
- **Tokens:** each phone gets its own token, and the laptop keeps only a hash of it.
- **Encryption:** everything goes over HTTPS and a WebSocket on TCP port 47860, with a certificate the laptop makes itself. The app remembers the certificate's fingerprint when it pairs and accepts no other certificate after that. Finding laptops on the network uses UDP port 47861.
- **Firewall:** the rules let in only the local network and Tailscale's `100.64.0.0/10` addresses.
- **Controls:** a short, fixed list. None of them ends processes, changes services, deletes files, or reads the clipboard or the password vault. The screen view, of course, shows whatever the laptop shows.

## Requirements

- Windows 11, x64
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0): the exe is framework-dependent
- Microsoft Edge WebView2 Runtime, which comes with Windows 11
- Administrator rights for some features: the Legion firmware switches, the overlay's FPS counter, the tools that change Windows, and installing remote control and pairing phones. Sunyx starts as a standard user and has a **Restart as admin** button.
- For remote control: an Android 11 or later phone on the same network as the laptop, or on the same Tailscale network

## Build

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). `build.cmd` looks for it in `%LOCALAPPDATA%\Microsoft\dotnet` first, then on `PATH`.

```bat
native\build.cmd
```

It does five things:

1. It builds the game overlay (`overlay\bin\SunyxOverlay.exe`) with the C# compiler that ships with Windows, so the overlay needs nothing else installed.
2. It builds the Android app (`phone\bin\SunyxRemote.apk`) with `phone\build.cmd`, without Gradle.
   - It needs the Android SDK (`%ANDROID_HOME%`, or `%LOCALAPPDATA%\Android\Sdk`) and a JDK (`%JAVA_HOME%`, or `%USERPROFILE%\.jdks`). Without them it skips this step and keeps the last APK.
   - It signs the app with the Android debug key in `%USERPROFILE%\.android\debug.keystore`, which it creates if it is missing, so a new build installs over the old one.
3. It publishes Sunyx Remote (`remote\bin\publish\SunyxRemote.exe`) with the Android app inside it.
4. It publishes the app as one exe, `native\publish\Sunyx.exe`, with the pages, the overlay and Sunyx Remote built in.
5. It copies that exe to your desktop as **`Sunyx.exe`**. If Sunyx is running, the running exe is moved aside first, so the build still works. Quit Sunyx from the tray and open it again to get the new build.

Add any argument (`native\build.cmd q`) to skip the pause at the end.

When remote control is installed, Sunyx updates Sunyx Remote to its own copy each time it starts as administrator. **Update it** on the Remote control page does the same.

## Project layout

| Folder | What it holds |
|---|---|
| [`native/`](native) | The app. `Api/` answers the pages: `lh.call(name, args)` in the page reaches `Api.Call`. `Core/` holds paths, settings, autostart, the tray and the crypto; `Hw/` holds WMI, the GPU, the Legion firmware and the live readings; `Web/` serves the pages from inside the exe. |
| [`renderer/`](renderer) | The pages: HTML, CSS and JavaScript, including the CSS-3D views (dashboard laptop, power deck, network bench, devices desk, lighting studio). They are served at `https://sunyx.local/`, and `native/Web/bridge.js` gives them `window.lh`. |
| [`overlay/`](overlay) | `SunyxOverlay.cs`, the game overlay. It is written in C# 5 so that Windows' own compiler can build it. |
| [`remote/`](remote) | Sunyx Remote. The service (`Service.cs`) starts an agent in the console session (`Agent.cs`). The agent captures the screen and sends the input (`Desk.cs`), serves HTTPS and the WebSocket (`Http.cs`, `Session.cs`), answers phones looking for laptops (`Discovery.cs`), and talks to Sunyx over an administrators-only pipe (`Pipe.cs`). `Controls.cs` is the whole list of controls, and `web/` is the page a phone shows. |
| [`phone/`](phone) | The Sunyx Remote Android app (`app.sunyx.remote`): a WebView with the laptop list, pairing and wake-on-LAN (`assets/`, `MainActivity.java`). |
| [`brand/`](brand) | The Sunyx brand kit: logo, mark, app icon, colours and font, and the `BrandKit.cs` that draws them. See its [README](brand/README.md). |

## Your data

Everything stays on the laptop, in `%APPDATA%\Sunyx`:

| File | What it is |
|---|---|
| `settings.json` | The app's settings |
| `vault.json` | The password vault, encrypted with your master password |
| `text-tools.bin`, `clips/` | Text shortcuts and clipboard history, encrypted with a key that Windows protects for your account only |
| `Local State` | That key. **Do not delete it**, or the clipboard history and text shortcuts can no longer be opened. |

The page engine's cache is in `%LOCALAPPDATA%\Sunyx\WebView2`. The game overlay keeps its settings in `%APPDATA%\SunyxOverlay`, and its program in `%LOCALAPPDATA%\Programs\SunyxOverlay`.

Sunyx Remote is installed in `%ProgramFiles%\Sunyx\Remote`. It keeps its certificate and the paired phones in `%ProgramData%\SunyxRemote`, which only SYSTEM and administrators can open. For each phone it stores only a hash of the phone's token. **Remove from this PC** on the Remote control page deletes both folders, so every phone has to pair again.

## Testing

These command-line options are for testing. Point them at a scratch folder, never at your real data folder.

| Option | What it does |
|---|---|
| `--profile <dir>` | Uses `<dir>` as the data folder. It also skips the single-instance lock, so a test copy can run next to your own. |
| `--shots <dir>` | Renders the pages off-screen to PNG files, plus `stats.txt`. Options: `--pages a,b`, `--wait ms`, `--warm ms`, `--width px`, `--eval @file.js`. |
| `--selftest --profile <dir>` | Checks the crypto and the data formats against scratch files |
| `--devtools` | Enables F12 |
| `--hidden` | Starts in the tray if "start hidden in the tray" is on. Start with Windows uses this. |

Screenshot and self-test runs never start the keyboard hook or the clipboard watcher. For the overlay, set `SUNYX_OVERLAY_DIR` to a scratch folder: both Sunyx and the overlay then keep its files there. Because the backend changes the system for real, tests should fake the answers to destructive calls in an `--eval` script rather than run them.

Sunyx Remote has a test copy that runs as you, without installing anything:

```bat
remote\bin\publish\SunyxRemote.exe --console --data <scratch dir> [--port n] [--no-discovery]
```

It shows a drawn test screen that lists the input it receives, and it only logs power actions and setting changes. Its pipe is `SunyxRemote-test-<port>`. Set `SUNYX_REMOTE_PIPE` to that name before starting a Sunyx test copy, and that copy's Remote control page shows the test copy. It then refuses to install or change anything.
