<p align="center">
  <img src="src/MonitorFlow.App/Assets/FrameShiftLogo.png" alt="FrameShift Logo" width="96" />
</p>

<h1 align="center">FrameShift</h1>

<p align="center">
  Native Windows 11 desktop app for effortless <strong>Desk ↔ Living-Room TV</strong> switching, multi-monitor profiles, HDR, audio routing, Console Mode, and gamepad automation.
</p>

<p align="center">
  <strong>English</strong> · <a href="README.es.md">Español</a> · <a href="docs/HOW_TO_USE.md"><strong>How to Use Guide →</strong></a>
</p>

<p align="center">
  <a href="https://github.com/neckron2105-cyber/FrameShift/actions/workflows/ci.yml">
    <img src="https://github.com/neckron2105-cyber/FrameShift/actions/workflows/ci.yml/badge.svg" alt="CI Status" />
  </a>
  <a href="https://github.com/neckron2105-cyber/FrameShift/releases">
    <img src="https://img.shields.io/github/v/release/neckron2105-cyber/FrameShift?include_prereleases&label=Release" alt="Latest Release" />
  </a>
  <a href="LICENSE">
    <img src="https://img.shields.io/badge/License-MIT-blue.svg" alt="MIT License" />
  </a>
  <img src="https://img.shields.io/badge/Platform-Windows%2011%20x64-0078D6.svg" alt="Windows 11 x64" />
  <img src="https://img.shields.io/badge/.NET-10%20%7C%20WinUI%203-512BD4.svg" alt=".NET 10 | WinUI 3" />
</p>

---

## Preview

<p align="center">
  <img src="docs/images/main-window.png" alt="FrameShift Main Window" width="820" />
</p>

<p align="center">
  <img src="docs/images/osd-steam.png" alt="Hardware OSD — Steam Big Picture" width="405" />
  &nbsp;
  <img src="docs/images/osd-xbox.png" alt="Hardware OSD — Xbox Game Mode" width="405" />
</p>

<p align="center">
  <img src="docs/images/controller-prompt.png" alt="2-Second Hold-to-Confirm Gamepad Overlay" width="440" />
</p>

---

## Features

### Reliable Multi-Monitor & Living-Room TV Switching
- **1-Click Profiles, Rollback & Pending Audio Retry:** Switch profiles from the main bar, system tray, or a configurable global hotkey (`Ctrl + Alt + P`). Includes a 1-click **Return to previous profile** button and separate video/audio status reporting with **Retry Audio** (zero display flicker if an HDMI TV or AVR finishes its handshake a few seconds late).
- **Safe Windows Topology Preservation:** Uses native `SetDisplayConfig` (`SDC_TOPOLOGY_SUPPLIED | SDC_ALLOW_PATH_ORDER_CHANGES`) to preserve your Windows-configured resolution, refresh rate, DPI scale, and HDR by default, with optional per-monitor overrides and a hard guard that never disables your last active screen.
- **Exact Monitor Identity:** Matches monitors by exact Windows device ID first and only falls back to EDID vendor/product when unambiguous—preventing identical monitor models from receiving each other's actions.
- **Test Before Committing (15 s):** Non-destructive profile preview with automatic 15-second rollback (defers launching/closing apps until confirmed), plus separate video and audio test actions in the Living Room Wizard.

### HDR & Calibrated Color Profiles
- **Native Windows 11 HDR Control:** Supports Windows 11 24H2+ `GET_ADVANCED_COLOR_INFO_2` / `SET_HDR_STATE` (with compatible fallback for earlier Windows builds).
- **Windows HDR ICC/ICM Profiles:** Automatically switch calibrated Windows HDR color profiles (`mscms.dll`) per monitor when HDR is enabled.

### Console Mode & Hardware OSD Telemetry
- **Automatic Console View Detection:** Detects **Steam Big Picture** and **Xbox App / Windows Game Mode** with optional automatic profile switching and revert on exit—always respecting later manual profile changes.
- **In-game notifications.** A top-center banner shows the profile, switch status, video mode and audio output. Clicks pass through to your game and the banner closes automatically.

### Xbox (XInput) & PlayStation (DS4 / DualSense) Gamepad Support
- **Per-controller profiles.** Automatic switching gives you 5 seconds to cancel. Choose what happens when each controller disconnects.
- **Desktop selector.** Preview displays and audio, change profile with `←` / `→` or `LB + RB + View`, or click the counter to open the list. Hold `A` or `✕` for 2 seconds to confirm.
- **Smart Real-World Guards:** Short dropouts ignored, mid-game battery-death revert protection, multi-controller conflict locking (a second controller connecting will not hijack the active gaming session), and Xbox Home long-press power-off filtering.

### Native Design & Resilience
- **Graphite Pro & Studio Daylight UI:** Dark, Light, and System themes, live English / Spanish localization, custom vector icons, dynamic wallpaper accent extraction, and **Exo 2** typography.
- **Protected Configuration:** Stored in `%AppData%\FrameShift\config.json` with automatic `.bak` backups, strict JSON import validation, corruption preservation, and zero-delay logon startup via per-user Task Scheduler.

---

## Download & Installation

1. Go to the [**Releases**](https://github.com/neckron2105-cyber/FrameShift/releases) page.
2. Choose your preferred package (both are self-contained and include **.NET 10** and **Windows App SDK** — no extra runtime needed):
   - **Windows Installer (Recommended):** `FrameShift-Setup-vX.Y.Z-win-x64.exe` — installs per-user into `%LocalAppData%\Programs\FrameShift` (no admin UAC prompt required) with a Start Menu shortcut and clean uninstaller.
   - **Portable ZIP:** `FrameShift-vX.Y.Z-win-x64-portable.zip` — extract anywhere and double-click **`Start-FrameShift.cmd`** (all runtime DLLs live neatly inside `app\`, or launch `app\FrameShift.exe` directly).

### Note on Windows SmartScreen
Because `FrameShift.exe` is an open-source build without a paid code-signing certificate, Windows Defender SmartScreen may display *"Windows protected your PC"* the first time you launch it.
- Click **More info → Run anyway** if you choose to run the prebuilt release.
- Every official release is built transparently by [**GitHub Actions**](.github/workflows/release.yml) directly from a verified commit on `main` and published alongside `SHA256SUMS.txt`. You can verify both the SHA-256 checksum and (for immutable releases) the GitHub release attestation before extracting:
  ```powershell
  # Verify SHA-256 checksum against SHA256SUMS.txt
  Get-FileHash .\FrameShift-v1.0.4-win-x64-portable.zip -Algorithm SHA256

  # Verify GitHub release asset provenance (requires GitHub CLI)
  gh release verify-asset v1.0.4 .\FrameShift-v1.0.4-win-x64-portable.zip --repo neckron2105-cyber/FrameShift
  ```
- For a second opinion on the published `v1.0.4` release files, see the independent VirusTotal reports:
  - [**Windows Installer (`FrameShift-Setup-v1.0.4-win-x64.exe`)**](https://www.virustotal.com/gui/file/1297378e1baa45c9841500ddb3f62266992d859141be9b57eecd04978d4cf7c4)
  - [**Portable ZIP (`FrameShift-v1.0.4-win-x64-portable.zip`)**](https://www.virustotal.com/gui/file/de75927d38a189ad0e645f6047a94155e8e43874cee86d20b7919246df6d225b)
- You can also audit and build the app yourself from source using the steps below.

---

## Requirements

- **OS:** Windows 11 (x64) — compatible with Windows 10 build 19041+ (24H2+ recommended for native HDR state APIs).
- **For building from source:** [.NET 10 SDK (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows (`dotnet --list-sdks` must show a `10.0` version).

---

## Build From Source

```powershell
# 1. Clone the repository
git clone https://github.com/neckron2105-cyber/FrameShift.git
cd FrameShift

# 2. Run the unit test suite
dotnet test tests\MonitorFlow.Core.Tests\MonitorFlow.Core.Tests.csproj -c Release -p:Platform=x64

# 3. Publish a clean self-contained portable folder into dist\ (Start-FrameShift.cmd + app\)
.\scripts\package-portable.ps1 -OutputDir dist
```

Then double-click **`dist\Start-FrameShift.cmd`** (or `Abrir-FrameShift.bat`).

---

## Known Limitations

- **Multiple identical Xbox controllers on one Xbox Wireless Adapter:** Windows exposes identical controllers paired to the same official USB dongle with indistinguishable hardware IDs in some scenarios; Bluetooth or distinct controller models can always be differentiated per-controller.
- **HDMI-CEC on desktop GPUs:** Standard desktop NVIDIA/AMD/Intel GPUs do not expose hardware HDMI-CEC pins to Windows. Turning a TV on/off automatically via HDMI-CEC requires external hardware (e.g. a Pulse-Eight USB-CEC adapter) or network/Smart TV wake automation.

---

## Project Structure

```text
├── src/
│   ├── MonitorFlow.Core/      # Display, HDR, Audio, Rules, Console Mode & XInput engine
│   └── MonitorFlow.App/       # WinUI 3 UI, Hardware OSD, Tray Icon & Dialogs (outputs FrameShift.exe)
├── tests/
│   ├── MonitorFlow.Core.Tests # xUnit tests covering rules, display matching, config & controllers
│   └── Test-TrayLifecycle.ps1 # Opens the app to test the tray, banners and every page in both languages
├── docs/images/               # README screenshots
└── .github/workflows/         # Automated CI build/test & self-contained GitHub Releases
```

---

## License, Security & Third-Party Notices

FrameShift is licensed under the [**MIT License**](LICENSE).  
To report a security issue privately, see [**SECURITY.md**](SECURITY.md).  
See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for third-party library and font attributions (including **Exo 2** under SIL OFL 1.1).
