# Changelog

All notable changes to **FrameShift** will be documented in this file.

## [1.0.5] - 2026-12-28

### Bug Fixes & Reliability
- **Brief display dropouts no longer trigger power-on rules:** A display that disappears and comes back within 10 seconds is treated as the same connection, and a failed Windows display query keeps the last known state.
- **Settings survive a damaged file:** If `config.json` can't be read, FrameShift loads the latest backup, keeps the original file and tells you.
- **Closing apps with a profile no longer blocks:** All apps close at the same time with one shared 3-second limit, and the result says which ones are still open.
- **Tray icon recovery:** The icon comes back after Explorer restarts, and is retried when the taskbar isn't ready at logon.
- **Clean updates and uninstall:** The installer can close FrameShift for you, and the uninstaller closes it and removes its startup entry. Portable copies are left alone.
- **Game Bar (`Win + G`) no longer counts as console mode:** Opening it keeps the current state.
- **Rotated displays stay rotated** after editing and saving their profile.
- **Steam Big Picture is detected when Steam is not in English:** FrameShift now recognizes translated window titles that keep "Big Picture", such as "Modo Big Picture de Steam".
- **The controller selector no longer takes focus from Steam or the game,** so the controller keeps working while it is open. Mouse clicks still work. With only PlayStation controllers connected it still takes focus, because Windows may not read them otherwise.
- **The selector and console banners open on the monitor in use** when you have several.
- **Turning the controller off always takes you back to where you started** when restoring is on, even if you changed profiles with the controller in between. Before, returning to the desk with the shortcut and then turning the controller off brought the TV back.
- **Short controller dropouts no longer move the displays or ask again:** The same controller has 10 seconds to come back. Holding Home to turn it off still goes back at once.
- **The way back is no longer lost.** If the controller turns off during a game or in Big Picture, the displays go back about 10 seconds after both are closed. If the desk monitor is asleep, FrameShift waits for it.
- **Each controller keeps its profile when Windows changes its ID,** for example on another USB port, and is asked about only once when Windows takes a moment to identify it.
- **The order in which you turn things on no longer matters:** If the TV is still off, the automatic switch waits for it for up to 2 minutes. This also applies to Big Picture and the Xbox app.
- **Connecting a controller no longer interrupts a fullscreen game or replaces the console mode profile.**
- **Launching a game from the Xbox app no longer ends console mode.**
- **Display changes that Windows rejects for a moment are retried,** and TV or receiver audio that wakes up late is selected by itself for up to 5 minutes.
- **Drop-down lists and tooltips are readable again:** The installer and portable ZIP were missing their background, so the text underneath showed through.

### UX Improvements
- **Change profiles with the D-Pad:** `←` / `→` switch profiles in the controller selector, alongside `LB + RB + View`. Works with Xbox and PlayStation controllers. On Xbox controllers the left stick works too.

### Languages
- **FrameShift follows the Windows language by default** (Spanish on Spanish Windows, English otherwise). Existing installations keep their choice.
- **Everything is now translated:** engine messages, notifications, the activity log, rule cards, default names and the Living Room wizard.

### Development
- Page logic moved to tested classes in `MonitorFlow.Core`, with the largest pages split by section.
- CI also tests the tray, every page in both languages, and the installer. Inno Setup is pinned and hash-verified.
- Updated Windows App SDK to 2.7.2, along with the build tools, test SDK and GitHub Actions.

## [1.0.4] - 2026-12-08

### Bug Fixes
- **Abort auto-switch countdown on controller disconnect:** Added `IsTriggerControllerConnected` checks in both `ConfirmProfilePromptWindow` and `XInputCoordinator.ExecutePromptAndApplyAsync` so disconnecting the specific controller that initiated the 5-second auto-switch countdown immediately cancels the switch—even if another controller remains connected.

## [1.0.3] - 2026-12-08

### UX Improvements
- **Disable & skip profiles with offline displays:** Profiles with any powered-off or disconnected required display are now disabled (`IsEnabled = false` / `MF_GRAYED` with `⚠` and tooltip) across the floating Quick Switcher, Controller Overlay, Quick Profile Bar, and System Tray, and are automatically skipped when cycling forward/backward (`Ctrl + Alt + P`, `Tab` / arrow keys, or `LB + RB + View`).
- **5-second cancel countdown for auto-switch controllers:** Turning on a controller configured for automatic profile switching now shows a 5-second auto-confirm countdown overlay (`AutoConfirmOnTimeout = true`) so you can press `B` / `○`, `Esc`, or click **Cancel switch** to abort — or let it reach `0s` (or press `A` / `✕`) to switch automatically.
- **About & Updates section in Settings:** Displays the FrameShift logo, running version badge, MIT license info, on-demand **Check for updates** button (queries GitHub Releases only when clicked), and direct links to Releases, Support/Issues, How to Use Guide, and GitHub.

## [1.0.2] - 2026-12-08

### Bug Fixes & Reliability
- **Fixed unexpected Living Room TV switch at Windows logon:** Removed `QUNS_BUSY` (`SHQueryUserNotificationState == 2`) from `GameDetectionService.IsGameInForeground()`, which Windows frequently reports during logon/lock-screen transitions and desktop activity even with no game running.
- **Strict Xbox Console Mode detection:** `GamingModeService` now triggers `XboxGameMode` only for real fullscreen Xbox Console / Game Bar foreground views rather than generic desktop games or windowed Xbox App windows.
- **Ordered background startup & persistent activity log:** Polling loops now start strictly after `RuleEngine`, `ProcessRuleEngine`, `XInputCoordinator`, and `GamingModeCoordinator` finish baseline initialization, and `ActivityLogger` now persists timestamped events to `%AppData%\FrameShift\activity.log` (with automatic 256 KB rotation) for fast troubleshooting.

## [1.0.1] - 2026-12-06

### Security & Reliability
- **Safe JSON profile import:** `ConfigStore.ImportFrom` now disables all imported `AppsToLaunch` and `AppsToClose` actions (`Enabled = false`) until the user explicitly reviews and re-enables them in the Profiles editor.
- **Complete preview rollback:** Canceling or timing out a 15-second profile preview now captures and restores pre-preview resolution, refresh rate, DPI scaling, HDR state, and color profile (`includeModeAndHdrOverrides: true`), and the UI checks `RevertProfilePreviewAsync` success before reporting rollback status.
- **CI/CD hardening:** Split Release workflow into read-only `build-and-verify` and write-scoped `publish-release`, pinned all GitHub Actions to full commit SHAs, removed inline `${{ ... }}` PowerShell interpolation, enforced SemVer tag + `main` ancestry validation, and added Dependabot (`nuget` + `github-actions`) and `SECURITY.md`.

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
