# AudioRoute

A lightweight, native Windows 11 floating desktop widget built with **C# + WPF on .NET 8** (zero third-party audio NuGet dependencies) for **1-tap system audio switching** and **isolated per-app Output/Input routing**.

Compiles natively for both **Windows ARM64 (`win-arm64`)** and **Windows x64 (`win-x64`)** as a zero-install, single-file standalone executable.

---

## Why I Built This

Switching microphones and speakers between meetings (Teams/Zoom) and everyday apps (browser, media) on Windows 11 normally requires digging through Sound Settings and Volume Mixer repeatedly. **AudioRoute** turns that into a compact, always-available floating card with 1-tap short alias buttons—designed for both mouse and multi-monitor touchscreen setups.

---

## Key Features

- **1-Tap Short Alias Quick-Switch Buttons:** Replaces slow dropdown menus with compact, customizable device pills (auto-shortened from Windows device names and editable live in Settings) for instant Output and Input switching.
- **Per-App Output & Input Isolation (No Profiles Needed):** Pin specific apps ("Focus Apps") with their native `.exe` icons and assign dedicated speaker/headset and microphone endpoints per app—or leave them on `Sys` (System Default). Closed apps stay pinned so rules auto-apply on launch.
- **Inline Per-App Volume & 3-State Indicators:** Live `Playing` / `Idle` / `Offline` status with inline playback volume sliders, 1-tap mute, and a 1-line collapsed strip.
- **Custom Ordering & Touch-First Ergonomics:** Drag-and-drop reordering (`⋮⋮`) for both Focus App cards and device buttons (with custom touch capture that prevents `ScrollViewer` / press-and-hold hijacking), plus full-band touch-scrubbable volume sliders.
- **Multi-Monitor & Per-Display Scaling:** Remembers physical window coordinates across displays and per-monitor vector UI scale (`85%–160%`, `Ctrl+` / `Ctrl-` / `Ctrl+0`).
- **Live Windows 11 Dark / Light Theme Sync:** Follows Windows `AppsUseLightTheme` in real time or lets you force Dark/Light with WCAG AA contrast.
- **Dual-State Tray Icon & Global Hotkeys:** Live red mic-muted indicator in both the widget header and system tray, `Ctrl+Alt+S` (show/hide), and `Ctrl+Alt+M` (toggle system mic mute).
- **Zero-Install Portable Settings:** Saves `settings.json` directly beside `AudioRoute.exe` (with automatic fallback to `%APPDATA%\AudioRoute` if run from a read-only folder).

---

## Architecture & Technical Highlights

| Layer | Implementation |
| --- | --- |
| **Audio Routing Engine** (`src/AudioEngine.cs`, `src/AudioPolicyConfig.cs`, `src/CoreAudioInterop.cs`) | Direct COM & WinRT interop (`IMMDeviceEnumerator`, `IPolicyConfig`, `IAudioPolicyConfigFactory`, `IAudioSessionManager2`) running on a dedicated MTA thread to eliminate STA UI deadlocks—no external audio libraries required. |
| **UI & Theming** (`src/MainWindow.cs`, `src/ThemePalette.cs`) | Pure code-behind WPF (`PerMonitorV2` DPI aware) with live `DynamicResource` Dark/Light palettes, borderless translucent card, fixed-height subviews, and floating click-through/undo toast overlays. |
| **App Discovery & Native Icons** (`src/AppDiscoveryService.cs`) | Enumerates running audio/desktop processes and installed apps with native icon extraction directly from `.exe` files. |
| **System Integration** (`src/HotkeyManager.cs`, `src/TrayIconManager.cs`, `src/SettingsManager.cs`) | Win32 global hotkeys, cached GDI-leak-free dual-state tray icons, single-instance named mutex + window activation event, and portable JSON persistence. |

---

## Download & Run

Download the latest standalone executable from [GitHub Releases](https://github.com/arpkan/audio-route/releases):
- `AudioRoute-win-arm64.exe` — Native Windows 11 ARM64 (Snapdragon / Copilot+ PCs)
- `AudioRoute-win-x64.exe` — Native Windows 11 / 10 x64 (Intel / AMD)

No installer required—place `AudioRoute.exe` in any writable folder and run it.

---

## Build from Source

### Prerequisites
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows

### Build Commands
```powershell
# Build both win-arm64 and win-x64 standalone executables into dist\
.\build.ps1 -Arch all

# Or target a single architecture
.\build.ps1 -Arch arm64
.\build.ps1 -Arch x64
```

Outputs are written to:
- `dist\AudioRoute-win-arm64.exe`
- `dist\AudioRoute-win-x64.exe`

---

## Note on Meeting Apps (Teams / Zoom)

Windows per-app routing controls an application while that app's own internal Speaker/Microphone setting is set to **Default / System Default**. If you manually pick a specific headset inside Teams or Zoom, the app's internal selection takes precedence until you switch it back to Default.

---

## Project Structure

```text
audio-route/
├── AudioRoute.csproj                    # .NET 8 WPF multi-RID project (win-arm64; win-x64)
├── build.ps1                            # One-command ARM64 / x64 single-file publisher
├── .github/workflows/build-and-release.yml
├── src/
│   ├── App.cs                           # Single-instance mutex & window-focus event
│   ├── AudioEngine.cs                   # Dedicated MTA Core Audio session & routing engine
│   ├── AudioPolicyConfig.cs             # WinRT IAudioPolicyConfigFactory per-app routing
│   ├── CoreAudioInterop.cs              # Direct Core Audio COM interface definitions
│   ├── AppDiscoveryService.cs           # Running/installed app discovery & icon extraction
│   ├── HotkeyManager.cs                 # Win32 global hotkeys (Ctrl+Alt+S / Ctrl+Alt+M)
│   ├── MainWindow.cs                    # Floating card UI, touch gestures, drag-reordering
│   ├── Models.cs                        # Settings & device data models
│   ├── SettingsManager.cs               # Portable settings.json & Windows Startup toggle
│   ├── ThemePalette.cs                  # Dark/Light palettes & smart default alias generator
│   └── TrayIconManager.cs               # Dual-state system tray icon & quick menu
└── docs/
    ├── audio-route-spec-v2.html         # Full product & architecture specification
    ├── audio-route-ui-v2.html           # Interactive UI design mockup
    └── bug-fix-log.html                 # Filterable changelog & bug-fix history
```

---

## License

[MIT](LICENSE)
