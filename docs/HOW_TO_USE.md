# How to Use FrameShift

<p>
  <strong>English</strong> · <a href="HOW_TO_USE.es.md">Español</a> · <a href="../README.md">← Back to README</a>
</p>

This guide walks through every section of **FrameShift** with real screenshots and short animations so you can set up reliable **Desk ↔ Living-Room TV** switching, HDR, audio routing, Console Mode, and gamepad automation in minutes.

## Contents

1. [Quick Start: Desk ↔ Living Room in 3 Minutes](#1-quick-start-desk--living-room-in-3-minutes)
2. [Displays — Live Topology & Quick Switching](#2-displays--live-topology--quick-switching)
3. [Profiles & Non-Destructive 15-Second Testing](#3-profiles--non-destructive-15-second-testing)
4. [Smart Rules & Per-Controller Gamepad Automation](#4-smart-rules--per-controller-gamepad-automation)
5. [Console Mode & Hardware OSD Telemetry](#5-console-mode--hardware-osd-telemetry)
6. [Activity Log & Troubleshooting](#6-activity-log--troubleshooting)
7. [Settings, Fast-Boot & Safe JSON Backups](#7-settings-fast-boot--safe-json-backups)
8. [System Tray & Keyboard Shortcuts](#8-system-tray--keyboard-shortcuts)

---

## 1. Quick Start: Desk ↔ Living Room in 3 Minutes

1. **Capture your Desk setup:** With your desktop monitor(s) and speakers active in Windows, open **Displays** and click **Capture profile**. Name it `Desk Mode` (or similar).
2. **Capture your Living Room TV setup:** Turn on your TV (or enable it from the **Displays** list), set it as Primary, pick your TV/AVR HDMI audio output, and click **Capture profile** again (`Living Room`).
3. **Switch in one click — or roll back anytime:** Use the quick profile bar, the system tray, or `Ctrl + Alt + P`. If your HDMI TV or AVR takes a few extra seconds to appear as an audio device, FrameShift keeps your current audio safe and gives you a zero-flicker **Retry audio** button.

<p align="center">
  <img src="images/guide/workflow-desk-to-tv.gif" alt="Desk to Living Room workflow animation" width="820" />
</p>

> **Tip:** You can also use **Rules → Wizard: Living Room TV** to pick your TV, HDMI audio device, and optional Steam Big Picture launch, with separate **Test video** and **Test audio** buttons before saving.

---

## 2. Displays — Live Topology & Quick Switching

<p align="center">
  <img src="images/guide/01-displays.png" alt="FrameShift Displays page" width="860" />
</p>

- **Quick Profile Bar (`PROFILES`):** Click any saved profile to apply it immediately.
  - A badge like `1D` / `2D` shows how many displays the profile activates.
  - A yellow warning icon (`⚠`) indicates one or more displays in that profile are currently powered off or unplugged.
  - After switching, a **Return to `<previous profile>`** button appears so you can jump back in one click.
- **Display Topology Canvas:** Visualizes active displays (`PRIMARY`, resolution, refresh rate) and standby displays side by side alongside your current Windows default audio output.
- **Detected Displays List:**
  - Adjust **Resolution & refresh rate**, **DPI Scale**, and **HDR Mode** live per monitor.
  - Enable a standby screen (**Enable display**) or disconnect an extra monitor (**Disconnect**). FrameShift always prevents disabling your last active display.
  - Known monitors that are powered off or unplugged stay visible in amber as **No signal** so you can still include them in profiles and rules.

---

## 3. Profiles & Non-Destructive 15-Second Testing

<p align="center">
  <img src="images/guide/02-profiles.png" alt="FrameShift Profiles editor" width="860" />
</p>

A **Profile** combines display topology, optional resolution/Hz/DPI/HDR overrides, Windows HDR ICC color profiles, default audio device, app launch/close actions, and an optional global hotkey:

- **Windows Settings Preserved by Default:** Leave **Override resolution, Hz, DPI scale, or position** unchecked so FrameShift only switches which screens are active/primary (`SetDisplayConfig` topology mode) while letting Windows keep your exact refresh rate, scaling, and HDR settings.
- **Per-Monitor HDR & Calibrated ICC Profiles:** Set **HDR** to *Leave unchanged*, *Enable HDR*, or *Disable HDR*. When set to *Enable HDR*, you can also select a calibrated Windows HDR ICC/ICM color profile for that display.
- **Audio & App Actions:** Scroll down inside a profile to choose a default playback device (or type a partial name such as `HDMI` / `AVR` when the device is currently asleep) and configure apps to launch or close (e.g., open `steam://open/bigpicture` when switching to Living Room).
  - **Import Safety (`v1.0.1+`):** When importing a shared JSON configuration, all imported launch/close app actions start **paused (unchecked)** until you review and re-enable them individually in this editor.
- **Test (15s) Before Committing:** Click **Test (15s)** in the top bar to preview display, HDR, and audio changes safely. Apps are **not** launched or closed until you click **Keep profile**. If the screen goes blank or you do not confirm within 15 seconds, FrameShift automatically restores your exact previous displays, resolution, scale, HDR, and audio.

<p align="center">
  <img src="images/guide/workflow-test-15s.gif" alt="15-second non-destructive profile test animation" width="540" />
</p>

---

## 4. Smart Rules & Per-Controller Gamepad Automation

<p align="center">
  <img src="images/guide/03-rules.png" alt="FrameShift Smart Rules page" width="860" />
</p>

<p align="center">
  <img src="images/guide/03b-rules-controllers.png" alt="Per-controller profiles and display hotplug rules" width="860" />
</p>

### Controller Trigger (Xbox XInput & PlayStation DS4 / DualSense)
Turn on your controller from the couch and switch to your TV profile without touching a mouse or keyboard:

- **2-Second Hold-to-Confirm Overlay:** When a controller connects, FrameShift shows a subtle floating switcher. Press **`←` / `→`** (D-Pad, or the left stick on Xbox controllers) or **`LB + RB + View`** to change profile, **hold `A` / `✕` for 2 seconds** to confirm, or press **`B` / `○`** to cancel.

<p align="center">
  <img src="images/controller-prompt.png" alt="Xbox hold to confirm" width="415" />
  &nbsp;
  <img src="images/controller-auto.png" alt="PlayStation automatic switch" width="415" />
</p>

- **Automatic switching.** You have 5 seconds to cancel with `B` or `○`. Disconnecting the controller during the countdown also cancels the switch. If the TV is still off, FrameShift waits for it for up to 2 minutes.
- **Going back.** Turning the controller off takes you back to where you started, if you chose to restore. Hold Home to turn it off and go back at once; otherwise FrameShift waits 10 seconds in case it was a dropout.
- **Per-Controller Individual Profiles (`+ Assign controller`):**
  - Assign different profiles to each controller (for example: Xbox controller → `Living Room` with **Automatic (no prompt)**; 8BitDo / PlayStation controller → `Gaming` with **Ask to confirm (2s)**).
  - Choose custom power-off behavior per controller: *Do nothing*, *Restore previous profile*, or *Switch to a specific profile*.
- **Real-World Gaming Protections:**
  - **Mid-game battery-death guard:** Keeps your active display profile if your controller disconnects while a fullscreen game or console view is running, and goes back about 10 seconds after you close them.
  - **Multi-controller conflict lock:** If Controller 1 already activated a profile and is still connected, connecting Controller 2 will not hijack the screen.
  - **Xbox Home power-off filter:** Holding the Xbox Guide button to turn off the controller will not falsely re-trigger the connect overlay.

### Display Hotplug & Game/App Rules
- **Wizard: Living Room TV:** Guided 1-minute setup to automatically switch when your TV turns on/off over HDMI, with independent **Test video** and **Test audio** buttons.
- **Display Hotplug Rules (`New display rule`):** Trigger a profile when a specific monitor connects or disconnects. Monitors are matched by exact Windows device ID first (with unambiguous EDID fallback) so two identical monitor models never collide.
- **Game & App Rules (`New app/game rule`):** Automatically switch to a gaming profile when a specific game or launcher starts, and revert when it exits—always respecting later manual switches.

---

## 5. Console Mode & Hardware OSD Telemetry

When **Console Mode** is enabled, FrameShift detects **Steam Big Picture** and **Xbox App / Windows Game Mode** and displays a non-intrusive, click-through top-center **Hardware OSD** (never steals focus from games):

<p align="center">
  <img src="images/osd-steam.png" alt="Hardware OSD — Steam Big Picture" width="415" />
  &nbsp;
  <img src="images/osd-xbox.png" alt="Hardware OSD — Xbox Game Mode" width="415" />
</p>

The overlay shows the platform, profile, resolution, refresh rate, HDR and audio output. Its icon and status text distinguish a successful switch from a partial switch or an error.

---

## 6. Activity Log & Troubleshooting

<p align="center">
  <img src="images/guide/04-activity.png" alt="FrameShift Activity Log" width="860" />
</p>

- Inspect timestamped events for display connect/disconnect detection, triggered rules, HDR switches, audio retries, and controller events.
- Click **Check displays** to force an immediate hardware scan and verify how Windows currently reports each display.
- If you ever need to report a bug, check `%AppData%\FrameShift\crash.log` (if present) and attach it to a [GitHub Issue](https://github.com/neckron2105-cyber/FrameShift/issues/new/choose).

---

## 7. Settings, Fast-Boot & Safe JSON Backups

<p align="center">
  <img src="images/guide/05-settings.png" alt="FrameShift Settings — Appearance, Displays and Hotkeys" width="860" />
</p>

<p align="center">
  <img src="images/guide/05b-settings-console-backup.png" alt="FrameShift Settings — System, Hardware Timings and Config Backup" width="860" />
</p>

- **Appearance & Language:** Switch between *Dark (Graphite Pro)*, *Light (Studio Daylight)*, or *Follow system (Windows)*; toggle **English / Español** live with zero restart; optionally enable **Dynamic wallpaper accent color**.
- **Display & Window Protection:**
  - **Protect Windows resolution, Hz, DPI scale, and HDR:** Keeps Windows modes untouched on topology-only profile switches.
  - **Keep active profile on display connect/disconnect:** Prevents an unruled display waking up or unplugging from disrupting your current screens or audio.
  - **Remember window positions per profile:** Saves and restores open desktop window layouts when switching between Desk and TV profiles.
- **System & Tray:**
  - **Start with Windows:** Registers a per-user Task Scheduler logon task (instant start minimized to tray, syncing a local mirror outside OneDrive if needed).
  - **Hardware Detection Timings:** Tune debounce and anti-loop cooldown (ms) if an HDMI receiver takes extra time to settle.
- **Configuration File & Backup:** Stored in `%AppData%\FrameShift\config.json` with automatic `.bak` rolling backups. Use **Export JSON...** / **Import JSON...** to share or restore setups safely (corrupted files are preserved rather than overwritten, and imported app actions are disabled until reviewed).

---

## 8. System Tray & Keyboard Shortcuts

| Action | How |
| --- | --- |
| Open floating Quick Switcher from anywhere | **`Ctrl + Alt + P`** (configurable in Settings) |
| Cycle profiles inside Quick Switcher | Press shortcut again or **`LB + RB + View`** on controller |
| Confirm switch from controller | **Hold `A` / `✕` for 2 seconds** |
| Switch profile / Return to previous / Retry HDMI audio / Pause rules | **Right-click the FrameShift tray icon** |
| Reopen main window from tray | **Double-click** (or right-click → Open) the tray icon |
