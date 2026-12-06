# Changelog

All notable changes to **FrameShift** will be documented in this file.

## [1.0.0] - 2026-12-06

### Highlights
- **Multi-monitor & Living-Room TV Profile Engine:**
  - Native Windows Display Configuration (`SetDisplayConfig` with `SDC_TOPOLOGY_SUPPLIED | SDC_ALLOW_PATH_ORDER_CHANGES`) that preserves Windows-managed resolution, refresh rate, DPI scaling, and HDR by default, with optional per-monitor overrides.
  - Exact monitor ID matching with unambiguous EDID fallback so identical monitor models are never confused.
  - Separate video and audio status reporting, **Retry HDMI Audio** button (zero display flicker), and 1-click **Return to previous profile** in the main bar and system tray.
  - Non-destructive **Test (15 s)** profile preview with automatic rollback (defers launching/closing apps until confirmed) and separate video/audio test buttons in the Living Room Wizard.
- **HDR & Calibrated Color Profiles:**
  - Native Windows 11 24H2+ HDR control (`GET_ADVANCED_COLOR_INFO_2` / `SET_HDR_STATE` with fallback) and Windows HDR ICC/ICM profile selection via `mscms.dll`.
- **Console Mode & Hardware OSD Telemetry:**
  - Automatic detection for **Steam Big Picture** and **Xbox App / Xbox Game Mode**.
  - Top-center click-through Hardware OSD (`WS_EX_NOACTIVATE | WS_EX_TRANSPARENT`) displaying live video/audio telemetry and a CAD topology map (`DP` / `HDMI` / `NO SIG`).
- **Xbox (XInput) & PlayStation (DS4 / DualSense) Gamepad Automation:**
  - Per-controller profile assignment with optional instant auto-switch and custom disconnect revert behavior.
  - 2-second hold-to-confirm overlay, mid-game battery-death revert protection, multi-controller conflict lock, and Xbox Home button long-press power-off filtering.
- **Reliability & UI:**
  - Automatic config backup (`.bak`), strict import validation, corruption preservation, and one-time migration from legacy `MonitorFlow` settings/scheduled tasks.
  - Graphite Pro (Dark), Studio Daylight (Light), and System themes with live English / Spanish switching, dynamic wallpaper accent extraction, and custom vector icons.
