<div align="center">

<img src="assets/audioroute.png" alt="AudioRoute Icon" width="76" />

# AudioRoute

**A lightweight, native Windows 11 floating widget for 1-tap system audio switching and isolated per-app output/input routing.**

Built with **C# + WPF on .NET 8** using direct **Windows Core Audio COM & WinRT interop** — zero third-party audio NuGet dependencies, compiled natively for both **ARM64** and **x64**.

[![Build & Release](https://github.com/arpkan/audio-route/actions/workflows/build-and-release.yml/badge.svg)](https://github.com/arpkan/audio-route/actions/workflows/build-and-release.yml)
[![Latest Release](https://img.shields.io/github/v/release/arpkan/audio-route?label=release&color=0078d4)](https://github.com/arpkan/audio-route/releases)
![Platform](https://img.shields.io/badge/Windows%2011-ARM64%20%7C%20x64-0078d4)
![Stack](https://img.shields.io/badge/.NET%208-C%23%20%2F%20WPF-512bd4)
[![License: MIT](https://img.shields.io/badge/license-MIT-2ea44f)](LICENSE)

</div>

---

## Preview

<table>
  <tr>
    <td align="center" width="33%">
      <img src="assets/audioroute-dark.png" alt="AudioRoute Dark Mode" width="275" />
      <br />
      <sub><strong>Dark Mode</strong> — Side-by-side Out | In card, pinned apps as cards, all other apps as one row of icons</sub>
    </td>
    <td align="center" width="33%">
      <img src="assets/audioroute-light.png" alt="AudioRoute Light Mode" width="275" />
      <br />
      <sub><strong>Light Mode</strong> — Live Windows 11 theme sync with WCAG AA contrast</sub>
    </td>
    <td align="center" width="33%">
      <img src="assets/audioroute-settings.png" alt="AudioRoute Settings" width="275" />
      <br />
      <sub><strong>Settings</strong> — Drag-to-reorder devices, hide clutter &amp; edit short aliases live</sub>
    </td>
  </tr>
</table>

---

## What It Solves

- **Side-by-Side 1-Tap Switching:** Compact 2-column **Output | Mic** System Default card keeps both touch volume sliders always visible above 2-up customizable alias grids (`Speakers`, `Headset`, `Monitor`, `Desk Mic`), replacing nested Windows Sound Settings and slow dropdowns.
- **Pinned Cards & Icon Row:** Keep the apps you use most as full cards at the top; every other app is a single icon. Click an icon to open its controls below the row, or use the pin button to move an app up or down. A blue dot means the app has its own device, a green dot means it is playing.
- **True Per-App Audio Isolation:** Add apps like **Microsoft Teams**, **Firefox**, or **Spotify** and assign independent speaker and microphone endpoints per executable—clean Speaker/Mic row icons and a Monitor default button with a live dashed ring make custom vs. system-default routes unmistakable at a glance.
- **Built for Multi-Monitor, Resizing & Touchscreens:** Freely resize width (`340–760 px`) and height (`Auto-fit` or custom scrollable height) with responsive single-row device reflow, persistent physical placement & size across displays, per-monitor UI scaling (`85%–160%`, also with `Ctrl +`, `Ctrl -` and `Ctrl 0`), and finger-friendly volume scrubbing and drag-and-drop reordering.

---

## Engineering Highlights

| Area | Implementation |
| --- | --- |
| **Direct Core Audio & WinRT Interop** | Calls Windows `IMMDeviceEnumerator`, `IPolicyConfig`, `IAudioPolicyConfigFactory`, and `IAudioSessionManager2` directly via custom COM/WinRT bindings—**zero external audio packages** (`NAudio`-free). |
| **MTA Thread Isolation** | Isolates all Core Audio COM/WinRT calls on a dedicated Multi-Threaded Apartment (MTA) worker thread to prevent UI-thread STA deadlocks and marshaling stalls. |
| **Native ARM64 & x64 Single-File Builds** | Cross-compiles self-contained standalone executables for both `win-arm64` (`PE 0xAA64`, zero Prism emulation) and `win-x64` (`PE 0x8664`) via a single script and GitHub Actions CI/CD. |
| **Touch-First WPF Ergonomics** | Custom pointer-capture engine disables Windows press-and-hold/flick interception and `ScrollViewer` pan hijacking so vertical touch drag-reordering (`TranslateTransform` without detaching visual nodes) and full-track volume scrubbing hold smoothly. |
| **Windows 11 System Integration** | `PerMonitorV2` DPI awareness, live `AppsUseLightTheme` syncing, cached GDI-leak-free dual-state tray icon (live mic-muted indicator), Win32 global hotkey (`Ctrl+Alt+M` show/hide), single-instance mutex, and portable `audioroute-settings.json`. |

---

## Architecture

```mermaid
flowchart LR
    UI["MainWindow (WPF STA)<br/>1-Tap Chips · Touch Drag · Live Theme"]
    Engine["AudioEngine (Dedicated MTA Thread)<br/>IMMDeviceEnumerator · IAudioSessionManager2"]
    WinRT["AudioPolicyConfig (WinRT)<br/>IAudioPolicyConfigFactory (Per-App Routes)"]
    Sys["System Integration<br/>TrayIcon · Global Hotkeys · AppDiscovery"]
    Store["SettingsManager<br/>Portable audioroute-settings.json · Startup Key"]

    UI <-->|Queued Calls / Live State| Engine
    Engine --> WinRT
    UI <--> Sys
    UI <--> Store
```

---

## Quick Start

### Option 1: Download Prebuilt Executable (Zero Install)
Grab the latest standalone binary from [**GitHub Releases**](https://github.com/arpkan/audio-route/releases):
- **`AudioRoute-win-arm64.exe`** — Native Windows 11 ARM64 (Snapdragon / Copilot+ PCs)
- **`AudioRoute-win-x64.exe`** — Native Windows 11 / 10 x64 (Intel / AMD)

Place `AudioRoute.exe` in any writable folder and run it. Settings are saved automatically beside the executable in `audioroute-settings.json`.

**Uninstall:** Turn off *Start with Windows* in Settings (if enabled), quit AudioRoute from the tray icon, and delete `AudioRoute.exe` and `audioroute-settings.json`.

### Option 2: Build from Source
Requires [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows:

```powershell
# Build both win-arm64 and win-x64 single-file executables into dist\
.\build.ps1 -Arch all

# Or build a single target
.\build.ps1 -Arch arm64
.\build.ps1 -Arch x64

# Run the built-in self-tests (reads your audio devices, never changes them)
Start-Process .\dist\AudioRoute-win-x64.exe -ArgumentList '--selftest' -Wait -PassThru
Get-Content "$env:TEMP\audioroute-selftest.txt"
```

### Option 3: Run It Inside PopDeck
[**PopDeck**](https://github.com/arpkan/pop-deck) hosts the whole suite in one edge rail and drawer. Click **`+`** on its rail and install AudioRoute from the Module Catalog, or drop `AudioRoute.PopDeck.dll` from the [latest release](https://github.com/arpkan/audio-route/releases/latest) into PopDeck's `modules\` folder.

> **Tip for Meeting Apps (Teams / Zoom):** Leave the Speaker & Microphone inside Teams/Zoom set to **System Default** so AudioRoute stays in control; selecting a specific device inside the app itself overrides Windows per-app routing until switched back to Default.

---

## Project Structure & Documentation

```text
audio-route/
├── AudioRoute.csproj                       # .NET 8 WPF multi-RID project (win-arm64; win-x64)
├── AudioRoute.Module.csproj               # Same source, built as a PopDeck module
├── module/                                # AudioRoutePopModule.cs: adapter for PopDeck
├── build.ps1                               # Native ARM64 / x64 single-file build script
├── .github/workflows/build-and-release.yml # Automated CI build & GitHub Release + SHA-256 sums
├── assets/                                 # Fluent Layered Glass app/tray icons & preview screenshots
├── src/
│   ├── App.cs                              # Single-instance mutex, focus-existing-window event & --selftest
│   ├── AudioEngine.cs                      # Dedicated MTA Core Audio & session volume engine
│   ├── AudioPolicyConfig.cs                # WinRT IAudioPolicyConfigFactory per-app routing
│   ├── CoreAudioInterop.cs                 # Direct Core Audio COM interface definitions
│   ├── AppDiscoveryService.cs              # Running/installed app discovery & native .exe icons
│   ├── HotkeyManager.cs                    # Win32 global hotkey (Ctrl+Alt+M show/hide)
│   ├── MainWindow.cs                       # Floating card UI, touch gestures & drag-reordering
│   ├── Models.cs                           # Settings & audio endpoint models
│   ├── SettingsManager.cs                  # Portable audioroute-settings.json & Windows Startup toggle
│   ├── ThemePalette.cs                     # Live Dark/Light palettes & smart alias generator
│   └── TrayIconManager.cs                  # Dual-state tray icon & quick-switch context menu
└── docs/
    ├── audio-route-spec-v2.html            # Full architecture & UX specification
    ├── audio-route-ui-v2.html              # Interactive browser-based UI prototype
    └── bug-fix-log.html                    # Filterable changelog & bug-fix history
```

### Companion Apps
- [**PopDeck**](https://github.com/arpkan/pop-deck) (`Ctrl+Alt+D`) — Host app that shows all four widgets together in one edge rail and drawer, with pop-out windows and saved dashboard layouts.
- [**CamTune**](https://github.com/arpkan/cam-tune) — Sibling Windows 11 floating widget for live webcam control (focus, exposure, white balance, presets, auto-restore, and side-docked live preview).
- [**CalQuick**](https://github.com/arpkan/cal-quick) — Sibling Windows 11 floating Month calendar widget with natural-text quick-add, side-docked Day Agenda, 2-way Outlook.com + Google Calendar sync, and zero-OAuth Public Holidays & `.ics` feeds.
- [**TimePulse**](https://github.com/arpkan/time-pulse) (`Ctrl+Alt+T`) — Sibling floating widget with 3 world clocks, live weather, and a color-scaled visual timer.

---

## Code Signing & Verification

Official release binaries are built automatically from tagged commits by public GitHub Actions workflows and are currently **unsigned**. On first run, Windows SmartScreen may show an *"Unknown publisher"* warning (choose *More info → Run anyway* only if you downloaded from the official releases page).

Every release from v2.10.0 on includes `SHA256SUMS.txt` and signed [GitHub Artifact Attestations](https://docs.github.com/en/actions/security-guides/using-artifact-attestations-to-establish-provenance-for-builds) (SLSA build provenance):

```powershell
# Verify build provenance with GitHub CLI
gh attestation verify AudioRoute-win-x64.exe --repo arpkan/audio-route
```

See [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md) for verification details, release approval roles, and privacy policy.

---

## License

Released under the [MIT License](LICENSE).
