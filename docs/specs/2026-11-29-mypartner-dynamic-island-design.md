# MyPartner — Dynamic Island & Personal Productivity Partner for Windows 10 & 11

**Date:** 2026-11-29
**Status:** Draft (Pending User Approval)
**Target Platform:** Windows 10 (version 2004 / build `19041`+) and Windows 11 (`10.0.26300.0`+, Evergreen WebView2 Runtime)

---

## 1. Overview, Intent, and The Why

**MyPartner** is a personal desktop companion for Windows 10 & 11 that brings the visual polish, spring-physics motion, and glanceable multitasking philosophy of Apple's Dynamic Island to the Windows desktop—elevated into an integrated personal productivity partner.

### Core Ethos: "Membantu, bukan mengganggu" (Helpful, Never Intrusive)
Desktop utilities fail when they steal keyboard focus, block clicks on browser tabs or title bars, or cover fullscreen games and videos. MyPartner is designed around strict peripheral awareness:
- It lives quietly at the top-center of the chosen monitor as a slim **Floating Pill** (default) or **Notch-style** bezel cutout (user-switchable).
- It stays transparent to mouse clicks outside its active shape, never steals focus during transient alerts or hover expansion, and auto-hides during fullscreen applications.
- It stays **100% offline-first and private**: all schedules, notes, checklists, focus history, file shelf references, and clipboard history live locally on the user's machine with zero cloud accounts or telemetry.

---

## 2. Goals, Non-Goals, and Anti-Goals

### Goals
- **Apple-Grade Visuals & Spring Motion (60–120fps):** True physics-driven animations (mass, stiffness, damping) with overshoot-and-settle behavior, mid-flight interruptibility, liquid split/merge for concurrent activities, `#000000` body with a subtle `1px` rim for contrast across light/dark wallpapers, and `tabular-nums` typography.
- **Complete Dynamic Island System Parity (Adapted Safely for Windows 10 & 11):**
  - Now Playing media controls + album-art dominant-color waveform & ambient glow via Windows SMTC.
  - Timers, Stopwatch, and Alarms.
  - Transient System HUDs (Volume/Mute, Brightness, Battery/Charging, Bluetooth device connect/disconnect, Caps Lock / Mic Mute state).
  - Real-time Camera (green) and Microphone (orange) privacy indicators.
  - File Shelf (Windows drag-and-drop staging zone) & Clipboard History.
  - Optional Windows notification bridge + internal MyPartner alerts.
  - Lightweight System Pulse (CPU, RAM, Battery, Network throughput).
- **Personal Partner Suite:**
  - Pomodoro timer with linked *Current Focus Task*, configurable intervals, gentle chimes, and daily/weekly focus statistics.
  - Local Calendar & Agenda Reminders with recurring events, imminent countdowns in the Island, and `.ics` file import.
  - Quick Scratchpad & Mini Checklist.
  - Gentle Wellness Nudges (hydration, 20-20-20 eye break, stretch) respecting Fullscreen and Do Not Disturb (DND).
- **Comprehensive Settings Panel:** Full customization of Floating Pill vs. Notch-style, dimensions, offsets, target monitor, trigger behavior, hotkeys, module toggles, and data backup/import.

### Non-Goals (v1)
- No cloud accounts, OAuth login, or live two-way Google/Outlook Calendar sync (local storage + `.ics` import only).
- No macOS or Linux support in v1.
- No DLL injection, API hooking, or `Explorer.exe` patching to suppress Windows 11's native volume/brightness flyouts (stability and OS-update safety take priority over hiding native flyouts).
- No third-party plugin SDK or extension marketplace in v1.
- **Deferred to Phase 2 (Separate Project):** J.A.R.V.I.S.-style AI Partner (Gemini API + voice/text interaction) is intentionally deferred to Phase 2 after Phase 1 ships cleanly; Phase 1 exposes a central Host Command Dispatcher so Phase 2 plugs in without rewrites (see §11).

### Anti-Goals (Failure Conditions Even If Features Technically Work)
- Stealing keyboard focus when a transient HUD, timer alert, or reminder appears.
- Blocking clicks on browser tabs, window caption buttons, or title bars outside the visible pill/card bounds.
- Appearing on top of fullscreen games, fullscreen video players, or presentations (unless explicitly summoned via global hotkey).
- Linear/stiff CSS transitions, frame drops, or Electron-level background RAM consumption.

---

## 3. Verified Target Environment & Constraints

Verified on the development machine & target OS floor:
- **Minimum Supported OS:** Windows 10 version 2004 (`build 19041+`, .NET TFM `net9.0-windows10.0.19041.0` / `TargetPlatformMinVersion 10.0.19041.0`) through Windows 11 (verified on `Microsoft Windows NT 10.0.26300.0`).
- **WebView2 Runtime Check (Windows 10 Compatibility):** Windows 11 includes Evergreen WebView2 Runtime out of the box, whereas older Windows 10 installations may lack it. On startup, the host checks `CoreWebView2Environment.GetAvailableBrowserVersionString()` and, if missing, displays a clear native dialog guiding the user to install Microsoft's official Evergreen WebView2 Runtime rather than failing silently.
- **SDKs / Runtimes:** `.NET 9.0.100 SDK`, `Node.js v24.18.0`, `Git`.
- **Packaging & Windows Package Identity:** Built and shipped with **Windows Package Identity (MSIX or Sparse Package)** using an `AppxManifest.xml` (signed with a local self-signed dev certificate / Windows sideloading) so WinRT `UserNotificationListener` works natively to mirror third-party Windows toast notifications.
- **Constraint:** No Rust toolchain (`rustc`/`cargo`) is installed; the architecture must build cleanly with `.NET 9` + `Node.js` without requiring additional native toolchains.

---

## 4. Approaches Considered & Selected Approach

### Approaches Considered
1. **Approach 1 — Hybrid Native .NET 9 Host (C# / Win32 / WinRT) + WebView2 UI (React + TypeScript + Framer Motion) [SELECTED]**
   - **How it works:** A native `.NET 9` WPF/Win32 host owns all OS integrations (SMTC media, Core Audio, WMI/DDC brightness, Bluetooth/battery, camera/mic privacy registry monitoring, fullscreen detection, global hotkeys, click-through hit-testing, native `DoDragDrop` File Shelf, clipboard listener, and local SQLite DB). The visual Island and Settings window render inside Windows 11's built-in Evergreen **WebView2**, powered by React, TypeScript, and Framer Motion spring physics.
   - **Trade-offs:** Dual-language codebase (C# + TypeScript) communicating over a typed JSON WebMessage bridge; expected active memory footprint ~80–130 MB.
2. **Approach 2 — 100% Native .NET 9 WPF (Pure C#)**
   - **How it works:** Single-language C# app rendering all UI and custom spring physics loops directly in WPF.
   - **Trade-offs:** Lowest RAM (~40–70 MB) and zero bridge overhead, but achieving Apple-level liquid morphing, dynamic album-art color extraction/glows, animated audio waveforms, and rich Calendar/Settings interfaces is significantly slower and more rigid in WPF XAML.
3. **Approach 3 — Electron + React + C# Sidecar**
   - **How it works:** Bundles full Chromium via Electron for the UI while still requiring a C#/.NET helper for Windows APIs.
   - **Trade-offs:** Largest binary size and highest RAM (~180–300 MB) for an always-on utility—strictly inferior to Approach 1 on Windows 11 where WebView2 is already part of the OS.

### Why Approach 1 Was Selected
Approach 1 delivers the closest possible match to Apple's visual polish and interruptible spring physics (~95%+ visual/motion parity) while keeping OS integrations 100% native and avoiding Electron's memory overhead.

---

## 5. Visual Design, State Machine, and Non-Intrusive Window Architecture

### 5.1 Visual Language & Styles
- **Surface:** Pure `#000000` (with optional subtle dark-glass translucency option in Settings), `1px solid rgba(255, 255, 255, 0.12)` inner/outer rim so the pill remains crisp against both pure-white and dark wallpapers, plus a soft ambient drop shadow (tinted softly by album art when music plays).
- **Typography:** System UI / SF-inspired clean sans-serif stack (`Segoe UI Variable` on Windows 11, falling back cleanly to `Segoe UI` on Windows 10, `Inter`, `system-ui`) with `font-variant-numeric: tabular-nums` on all countdowns, clocks, and metrics so digits never jitter.
- **Two Switchable Form Factors:**
  1. **Floating Pill (Default):** Capsule centered horizontally at the top of the target monitor, floating with configurable top margin (default `10px`).
  2. **Notch-Style:** Anchored flush (`0px` top offset) to the monitor's top edge with smooth concave outer shoulder curves (`border-radius` + SVG/clip-path ears) mimicking hardware display cutouts.

### 5.2 Dynamic Island State Machine
| State | Visual & Behavior | Transition & Triggers |
|---|---|---|
| **Hidden** | Completely invisible & fully click-through (`WS_EX_TRANSPARENT`). | Triggered automatically when a fullscreen app/game/video occupies the target monitor, or via manual Hide / hotkey. **Fullscreen & Manual-Hide Precedence:** System HUDs (volume, brightness, Bluetooth) and Wellness Nudges remain visually suppressed in both `Hidden` modes; Alarms, Timers, and Agenda Reminders still play their audio chime (plus a brief visual wake *only* on manual-Hide if the user enables "Wake on Alarm", whereas Fullscreen never steals screen overlay). When explicitly summoned over a Fullscreen app via `Ctrl+Alt+Space`, collapsing `Expanded` automatically returns the Island to `Hidden`. |
| **Idle** | Slim, calm pill (`~126×32px` default, scalable). Configurable content: pure minimal black, subtle clock, or tiny ambient status dot. | Default resting state when no live activities are active. |
| **Compact** | Expands horizontally (`~210–280×36px`) into **Leading** (left) and **Trailing** (right) slots for 1 primary live activity (e.g., album art + waveform; timer icon + `24:59`; imminent event + `in 5m`). | Automatic when 1 live activity becomes active. |
| **Split / Minimal** | Separates smoothly into the primary **Compact** pill plus 1 detached circular/mini **Secondary Bubble** (`~36×36px`) beside it when 2+ live activities run concurrently. | Liquid separation/merge spring animation. Clicking or scrolling on the secondary bubble swaps primary/secondary focus or cycles through additional background activities. |
| **Transient (Alert / HUD)** | Temporarily morphs (`~260–320×44–56px`) to display a crisp feedback pill (Volume, Brightness, Battery/Charging, Bluetooth, Caps Lock/Mic, Wellness Nudge, or toast summary), then springs back cleanly after `1.8s–3.0s`. | Interruptible mid-flight: rapid volume/brightness steps extend the timer and animate smoothly in place without restarting or stealing focus. |
| **Expanded** | Morphs into an interactive rounded card (`~380–440px` wide, adaptive height) with top navigation tabs and rich controls. | Opens on **hover** (~220ms debounce to avoid accidental triggers when moving cursor to browser tabs), **click**, or **global hotkey**. Collapses on mouse leave after ~300ms grace period, `Esc`, or clicking outside (auto-collapse paused while typing in an input, dragging a file, or pinned open). |

#### Activity Priority Rules (When >2 Live Activities Run Simultaneously)
1. **Critical / Actionable Alerts:** Active Alarm ringing / Imminent reminder requiring Snooze/Dismiss.
2. **Active Time-Sensitive Tasks:** Running Pomodoro session or active Timer/Stopwatch.
3. **Active Media:** Playing SMTC media session (paused media demotes below active timers after a short grace window).
4. **Imminent Agenda:** Upcoming event within its configured countdown lead window.
5. **Background / Passive:** System Pulse or paused media.
Users can cycle the secondary/primary slots by scrolling or clicking the secondary bubble, or view everything at once in the `Live` tab of Expanded mode.

### 5.3 Expanded Navigation & Dedicated Settings Window
Inside **Expanded** mode, a compact top pill-tab bar switches smoothly between:
- **`Live`**: All currently active activities (Now Playing full card, active Pomodoro/Timers, imminent Agenda, Privacy app detail).
- **`Focus`**: Pomodoro controls, cycle progress, linked *Current Focus Task*, and today's focus stats.
- **`Agenda`**: Mini monthly calendar, today/upcoming events, quick-add event, and `.ics` import button.
- **`Notes`**: Quick Scratchpad + Mini Checklist (with one-click "Set as Focus Task").
- **`Shelf`**: File Shelf drop/drag zone + Clipboard History list.
- **`System`**: Live CPU/RAM/Battery/Network breakdown + quick volume/brightness sliders + active mic/camera app list.
- **Gear (`⚙`) Button**: Opens the dedicated **Settings Window** (standard windowed WebView2 surface so rich configuration doesn't cram the compact Island).

A **System Tray icon** provides always-available fallback controls: *Show / Hide Island*, *Toggle Do Not Disturb*, *Toggle Privacy Mode*, *Open Settings*, *Quit*.

### 5.4 Non-Intrusive Native Window Architecture (Windows 10 & 11 Details)
- **OS Compatibility Baseline:** All chosen native APIs (`DwmExtendFrameIntoClientArea`, `WS_EX_NOACTIVATE`/`WS_EX_TRANSPARENT`, SMTC, Core Audio, `UserNotificationListener`, `CapabilityAccessManager`, DPAPI, MSIX/Sparse Package) are supported from Windows 10 version 2004 (build 19041+) through Windows 11. Top-edge browser tab non-interference applies across both OSes, and Windows 11 Snap Layouts non-interference is preserved on Windows 11.
- **Transparent Topmost Surface Without Airspace Bugs:** Use a borderless, topmost Win32/WPF host window configured with `DwmExtendFrameIntoClientArea` (`MARGINS(-1)`) and WebView2 `DefaultBackgroundColor = Color.Transparent` (or `WebView2CompositionControl`), explicitly avoiding WPF `AllowsTransparency="True"` + `HwndHost` airspace rendering bugs.
- **Bounded Overshoot Canvas:** The host window is sized to the maximum Expanded bounding box + spring overshoot + shadow margin (e.g., `540×520px`, scaled per DPI and user scale setting), centered horizontally at the top of the selected monitor so spring overshoot and shadows never clip.
- **Precision Click-Through:** The UI reports active interactive DOM rectangles (`island:setHitRects` for the pill, detached bubble, and expanded card) to the Host whenever layout/state changes. A lightweight cursor monitor (low-overhead polling at ~60Hz only while cursor is near the top monitor band or Island is expanded, or `WM_NCHITTEST`) toggles `WS_EX_TRANSPARENT` dynamically: when the pointer is outside the reported shapes, 100% of clicks pass straight through to browser tabs and title bars underneath.
- **Zero Focus Stealing:** The window carries `WS_EX_NOACTIVATE` and `WS_EX_TOOLWINDOW` by default so it never appears in Alt+Tab or the taskbar and never steals focus on HUD/Transient popups or hover expansion. Focus is requested *only* when the user explicitly clicks an editable input (e.g., Scratchpad, Checklist, Quick Event) via `island:requestFocus`, and `WS_EX_NOACTIVATE` is restored immediately upon blur or collapse (`island:releaseFocus`).
- **Fullscreen Auto-Hide:** Polls `SHQueryUserNotificationState` (`QUNS_BUSY`, `QUNS_RUNNING_D3D_FULL_SCREEN`, `QUNS_PRESENTATION_MODE`) combined with checking whether the foreground window (excluding desktop shells `Progman` and `WorkerW`) covers the full bounds of the *target monitor* where the Island resides. Transitions to `Hidden` automatically unless explicitly summoned by the user's global hotkey.
- **Production Asset Hosting:** Built React assets are bundled with the app and served locally via WebView2's `SetVirtualHostNameToFolderMapping` (`https://app.mypartner.local/`), while development connects to the local Vite dev server.

---

## 6. Feature Modules (Complete v1 Specification)

### 6.1 Media Now Playing
- **Source:** WinRT `GlobalSystemMediaTransportControlsSessionManager` (supports Spotify, Chrome/Edge/YouTube, Apple Music, VLC, etc.).
- **Features:** Album art thumbnail, dominant color extraction (for animated multi-bar audio waveform and subtle pill glow), track title/artist, live progress bar + interactive scrub/seek in Expanded mode, Play/Pause/Previous/Next buttons, and mouse-wheel scroll over the compact/expanded media area to adjust system volume.

### 6.2 Pomodoro & Focus Partner
- **Features:** Configurable Focus (default 25m), Short Break (default 5m), Long Break (default 15m), and cycles-before-long-break (default 4).
- **Partner Integration:** Links directly to a *Current Focus Task* selected from the Mini Checklist (shown in Expanded and subtly in Compact tooltip/title), plays a gentle optional chime on phase completion, optionally auto-pauses playing media during breaks or focus transitions (user setting), and logs completed sessions to SQLite for daily/weekly focus summaries.

### 6.3 Timer, Stopwatch, and Alarms
- **Timers:** Preset quick-start buttons (`5m`, `10m`, `15m`, `30m`) + custom duration & label; multiple concurrent timers supported; circular progress ring in Compact mode.
- **Stopwatch:** Live `tabular-nums` elapsed counter + Lap recording in Expanded mode.
- **Alarms:** Local scheduled alarms (one-time or recurring days of week) triggering a high-priority Transient/Expanded alert with **Snooze** (configurable, default 5m) and **Dismiss**.

### 6.4 Local Calendar & Agenda Reminders
- **Calendar UI:** Monthly mini-grid with event indicator dots + chronological Today & Upcoming agenda list inside the `Agenda` tab.
- **Events & Reminders:** Create/edit/delete events with title, date, start/end time, optional notes, optional recurrence (`none`, `daily`, `weekly`), and lead-time reminder (`5m`, `15m`, `30m`, `1h` before).
- **Live Island Presence:** When an event enters its configured imminent window (e.g., 15 minutes prior), it surfaces as a Live Activity countdown (`Meeting · 12m`) and fires a clean reminder alert at trigger time.
- **`.ics` Import:** Standard iCalendar (`.ics`) file picker in `Agenda` and `Settings` to import external schedules offline into the local SQLite database.

### 6.5 Quick Scratchpad & Mini Checklist
- **Scratchpad:** Fast, auto-saving plain-text / lightweight markdown notes stored locally; supports multiple quick notes or a persistent pinned pad.
- **Mini Checklist:** Today's actionable task items with completion toggle, reorder/delete, and a one-click **"Focus"** button that binds the task as the Pomodoro *Current Focus Task*.

### 6.6 File Shelf & Clipboard History
- **File Shelf (Drop Zone):**
  - Dragging any file(s) directly onto the visible Island pill bounds automatically expands the Island into a glowing **Drop Zone** (when `Hidden`, drag-over detection stays inactive so nothing interferes). Crucially, drag-over detection is strictly scoped to the visible pill bounds—never a wide top-edge strip—so it cannot intercept **Windows 11 Snap Layouts** or **maximized browser tab drags**.
  - Stores **file references** (absolute path, file name, size, extracted system icon/image thumbnail) in SQLite—never duplicates large files on disk.
  - Supports **native Win32 `DoDragDrop` (`CF_HDROP`) drag-out** from the `Shelf` tab directly into Explorer, browsers, Discord, email clients, etc., plus quick actions: *Open File*, *Reveal in Explorer*, *Copy Path*, and *Remove from Shelf*. Missing/deleted source files are clearly marked.
- **Clipboard History:**
  - Listens via Win32 `AddClipboardFormatListener` (filtering out self-triggered writes, sensitive/empty payloads, and honoring Windows clipboard exclusion formats `ExcludeClipboardContentFromMonitorProcessing` and `CanIncludeInClipboardHistory` so password managers never get recorded).
  - Stores recent text snippets and bitmap/image thumbnails encrypted at rest via Windows DPAPI (configurable retention cap, default 20 non-pinned items, plus optional auto-expire / clear-on-Windows-lock). Never writes clipboard contents to diagnostic logs.
  - Supports **Pin/Favorite**, **One-Click Copy**, **Pause Capture**, and **Clear Unpinned**.

### 6.7 System HUDs (Transient Alerts)
- **Volume & Mute:** Core Audio `IAudioEndpointVolume` callback listener; shows smooth horizontal level bar + speaker/mute icon.
- **Brightness:** WMI (`WmiMonitorBrightness` / `WmiMonitorBrightnessMethods`) for laptop internal displays + DDC/CI best-effort for external monitors; gracefully hides slider/HUD on monitors that do not expose software brightness.
- **Battery & Charging:** `SystemInformation.PowerStatus` + power mode notifications; shows charging bolt animation, percentage, and low-battery warnings.
- **Bluetooth Devices:** WinRT/PnP device watcher for audio/peripheral connect & disconnect events, showing device name, icon, and battery level when exposed by Windows.
- **Key State / Mic Mute:** Brief transient flash for `Caps Lock` on/off and hardware/system microphone mute toggle.

### 6.8 Privacy Indicators
- Monitors Windows `HKCU`/`HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore` (`webcam` and `microphone` subkeys with `LastUsedTimeStop == 0`) via registry change notifications (`RegNotifyChangeKeyValue`) plus lightweight verification.
- Displays Apple-style **Green Dot** (Camera active) and **Orange Dot** (Microphone active) inside the pill, and reveals which app is currently using the sensor inside the `System` / `Live` expanded view.

### 6.9 System Pulse
- Lightweight performance sampling (CPU %, RAM used/total, Battery %, Network up/down KB/s) polled efficiently (e.g., 2s interval when `System` tab is open or compact pulse enabled; minimal overhead otherwise).
- Optional threshold alert (e.g., high CPU/RAM spike nudge, off by default so it never nags unnecessarily).

### 6.10 Wellness Nudges
- Configurable periodic reminders for **Drink Water**, **20-20-20 Eye Break**, and **Stretch / Posture**.
- Delivered as gentle, non-focus-stealing Transient pills; automatically suppressed/deferred while in Fullscreen or Do Not Disturb (DND) mode.

### 6.11 Notifications Bridge (Third-Party & Internal)
- Displays internal MyPartner reminders/timers/nudges cleanly.
- Bridges third-party Windows toast notifications (e.g., WhatsApp, Discord, Email, system alerts) via WinRT `UserNotificationListener` (enabled by `userNotificationListener` capability in `AppxManifest.xml` with MSIX/Sparse Package identity) into sleek Transient Island alerts once the user grants Windows Notification Access permission; includes an optional per-app mute/filter list in Settings and degrades cleanly to internal-only alerts if permission is declined.
- **Privacy Guarantees:** Bridged third-party notifications live **in RAM only** (ephemeral, never written to SQLite or disk logs) and respect **Privacy Mode** (redacts message body to e.g. `"New message from WhatsApp"` during screen sharing or shoulder-surfing).

### 6.12 Comprehensive Settings Window
Organized into 4 clean sections:
1. **Appearance:** Style (`Floating Pill` vs `Notch-style`), scale (`85%–130%`), vertical top margin (Floating Pill), rim border intensity, album-art ambient glow toggle, Idle state content (`Minimal Black`, `Clock`, `Clock + Pulse`), animation feel (`Snappy`, `Balanced`, `Soft`).
2. **Behavior & Monitors:** Target monitor selector (Primary / specific display + automatic DPI handling), Trigger mode (`Hover + Click` vs `Click Only`), hover open delay (`100–500ms`, default `220ms`), mouse-leave collapse delay (`150–800ms`, default `300ms`), Fullscreen auto-hide toggle, Global Hotkeys (Toggle Expand, Toggle Hide/Show, Toggle Focus/Pomodoro, Quick Note), Launch at Windows Startup via WinRT **`StartupTask`** (`windows.startupTask` in `AppxManifest.xml`).
3. **Modules:** Individual enable/disable switches and module-specific settings (Pomodoro durations & auto-pause media, Wellness nudge intervals, Clipboard cap & pause, System HUD toggles, Privacy dot toggle, Notification bridge toggle + per-app notification mute/filter).
4. **Privacy & Security:** **Privacy Mode** toggle & global hotkey (masks notification previews & sensitive note previews), Clipboard auto-expire / clear-on-Windows-lock toggle, Windows DPAPI encryption status indicator for Scratchpad & Clipboard data.
5. **Data & Backup:** Import `.ics` calendar file, Export/Import JSON backup of notes/tasks/events/settings (with schema & path validation), Clear clipboard/shelf history, Open local data folder.

---

## 7. Data Persistence & Typed Bridge Contract

### 7.1 Local SQLite Database
Stored via `Windows.Storage.ApplicationData.Current.LocalFolder` (`LocalState\mypartner.db` under the MSIX/Sparse Package local app data folder, avoiding `%LOCALAPPDATA%` path virtualization issues; a single storage-path helper falls back to `%LOCALAPPDATA%\MyPartner\` only during unpackaged unit tests). Sensitive content (`scratchpad_notes.content`, `clipboard_history.text_content`, and saved clipboard image blobs) is encrypted transparently at rest using **Windows DPAPI (`ProtectedData`, `DataProtectionScope.CurrentUser`)**. Created automatically on first launch with schema migrations:
- `settings` (`key TEXT PRIMARY KEY, value_json TEXT, updated_at TEXT`)
- `pomodoro_sessions` (`id, task_id, phase, duration_sec, completed, started_at, ended_at`)
- `timers_alarms` (`id, kind ['timer'|'alarm'], label, duration_sec, target_time, recurrence_json, enabled, created_at`)
- `calendar_events` (`id, title, notes, start_at, end_at, recurrence, reminder_minutes, source ['local'|'ics'], external_uid, created_at`)
- `checklist_items` (`id, text, completed, is_focus_task, sort_order, created_at, completed_at`)
- `scratchpad_notes` (`id, title, content, pinned, updated_at`)
- `file_shelf_items` (`id, file_path, display_name, file_size, added_at`)
- `clipboard_history` (`id, content_type ['text'|'image'], text_content, image_path, pinned, created_at`) *(captured clipboard images stored as PNG thumbnails under `LocalFolder\clipboard_images\`)*

### 7.2 Typed Host ↔ UI Bridge (`WebMessage` JSON Envelope)
Every message uses `{ id?: string, type: string, payload: object }`:
- **Host → UI (State & Events):**
  - `app:bootstrap` (initial settings, monitor info, theme, DB snapshot)
  - `island:command` (`toggleExpand`, `toggleHide`, `openTab`, `setDnd`)
  - `media:state` (playback status, title, artist, albumArtDataUrl, accentColor, positionSec, durationSec)
  - `hud:transient` (`volume`, `brightness`, `battery`, `bluetooth`, `keyState`, `wellness`, `notification`)
  - `privacy:state` (`cameraActive`, `cameraApps[]`, `micActive`, `micApps[]`)
  - `system:pulse` (`cpuPercent`, `ramUsedGb`, `ramTotalGb`, `batteryPercent`, `isCharging`, `netUpKbps`, `netDownKbps`)
  - `shelf:dragState` (`isDraggingOverDesktopTop`) & `shelf:updated`
  - `clipboard:updated`
  - `fullscreen:state` (`isFullscreen`)
- **UI → Host (Actions & Queries):**
  - `island:setHitRects` (array of active DOM `{ x, y, width, height, radius }` in CSS/DIP coordinates for click-through hit-testing)
  - `island:requestFocus` / `island:releaseFocus` (safe activation only during text input)
  - `media:control` (`playPause`, `next`, `previous`, `seek`)
  - `audio:setVolume` / `audio:toggleMute` & `display:setBrightness`
  - `shelf:startDragOut` (`{ itemId }`, triggers native `DoDragDrop` with `CF_HDROP`), `shelf:openFile` (`{ itemId }`, restricted to safe non-executable file types), `shelf:revealFile` (`{ itemId }`), `shelf:removeItem`, `shelf:pickFiles`
  - `clipboard:copyItem`, `clipboard:togglePin`, `clipboard:deleteItem`, `clipboard:clearUnpinned`
  - `data:crud` (typed commands for Pomodoro logs, Timers/Alarms, Calendar events, Checklist, Scratchpad, Settings)
  - `calendar:importIcs` (opens native file dialog, parses `.ics`, saves events)
  - `app:openSettingsWindow`, `app:setStartup`, `app:exportBackup`, `app:importBackup`

> **Phase 2 Readiness (Host Command Dispatcher):** All module actions (Pomodoro, Timers/Alarms, Calendar, Notes/Checklist, Media, Audio/Brightness) route through a single validated **Host Command Dispatcher** in C# so Phase 2 (J.A.R.V.I.S. local commands & Gemini tool calling) can invoke them through the exact same audited surface.

---

## 8. Security, Privacy & Hardening Architecture

Even though MyPartner is an offline personal desktop utility, it handles high-value local assets (clipboard history, chat notifications, private notes, and local file references) on a hybrid `.NET 9 + WebView2 + MSIX` stack. All controls below follow **Microsoft WebView2 Security Best Practices**, **OWASP Desktop/Web hardening**, and **bug-bounty threat modeling** against XSS→IPC→RCE chains, data exfiltration, and parser DoS.

### 8.1 Threat Model & Crown Jewels
- **Crown Jewels:** Clipboard contents (potential tokens/OTP/snippets), third-party notification previews (WhatsApp/Discord/Email), Scratchpad notes, local file system access via C# host.
- **Primary Attack Vectors:** Malicious content in external Windows toast notifications, media metadata, `.ics` calendar imports, clipboard payloads, or JSON backups attempting Second-Order XSS in WebView2 → IPC bridge abuse → arbitrary file/command execution or network exfiltration.

### 8.2 WebView2 Sandbox & IPC Bridge Hardening (Anti-RCE)
- **Strict Origin Verification:** Every `WebMessageReceived` handler in C# MUST verify `e.Source` matches the exact trusted origin (`https://app.mypartner.local/` in Release; exact local Vite origin in Dev) before parsing or dispatching any command.
- **No Raw Host Objects:** `AreHostObjectsAllowed` is set to `false`; `AddHostObjectToScript` is **never** used. All communication passes through the typed JSON WebMessage schema with strict command-name allowlisting and payload validation in C#.
- **Release Browser Lockdown:** In Release builds, disable `AreDevToolsEnabled`, `AreDefaultContextMenusEnabled`, `IsStatusBarEnabled`, and `AreBrowserAcceleratorKeysEnabled`. Block all external navigations in `NavigationStarting` (allow only the trusted local virtual host) and cancel `NewWindowRequested`.
- **Isolated Profile & Virtual Host:** Store WebView2 `UserDataFolder` inside `ApplicationData.Current.LocalFolder\WebView2Data`. Map `https://app.mypartner.local/` exclusively to the compiled `ui-dist/` folder using `CoreWebView2HostResourceAccessKind.Deny` for external resources.
- **Strict Content Security Policy (CSP) (Anti-Exfiltration):** Enforce via meta/response headers:
  `default-src 'self'; script-src 'self'; connect-src 'none'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; img-src 'self' data: blob:; style-src 'self' 'unsafe-inline';`
  Because `connect-src 'none'` is enforced by Chromium/WebView2, even a hypothetical UI compromise cannot exfiltrate clipboard, notes, or notification data over the network.

### 8.3 File Shelf & Shell Execution Protection
- **ID-Only Lookups (No Arbitrary Paths from UI):** `shelf:openFile`, `shelf:revealFile`, and `shelf:startDragOut` accept **only a registered SQLite `itemId`**—never raw filesystem paths or URI strings supplied by the WebView2 UI.
- **Path Validation:** C# canonicalizes stored paths (`Path.GetFullPath`), requires local rooted paths, rejects UNC network paths (`\\server\share`), rejects URI schemes (`http:`, `ms-*`, `file:`), and never auto-executes files upon drop.
- **Dangerous Extension Blocklist:** Direct `ShellExecute` launching via `shelf:openFile` is blocked for executable/script formats (`.exe`, `.bat`, `.cmd`, `.ps1`, `.vbs`, `.vbe`, `.js`, `.jse`, `.wsf`, `.wsh`, `.lnk`, `.scr`, `.hta`, `.msi`, `.com`, `.pif`, `.reg`). Attempting to open these safely falls back to **Reveal in Explorer** (`explorer.exe /select,...`) so one click in the UI can never trigger arbitrary code execution.

### 8.4 Untrusted External Input Sanitization (Anti-Second-Order XSS & Parser DoS)
- **Zero Unsafe DOM Sinks:** `dangerouslySetInnerHTML`, `innerHTML`, `outerHTML`, `document.write`, `eval`, and `new Function` are prohibited across `src/MyPartner.UI`. All external text (Windows notifications, SMTC track titles, `.ics` summaries, clipboard text) is rendered strictly via React's escaped text nodes.
- **Scratchpad Safe Markdown:** Rendered via a pure AST/allowlist renderer with raw HTML disabled. Links are restricted strictly to `https://` and `http://` schemes (blocking `javascript:`, `file:`, `ms-*:` protocol handlers) and opened only after C# `Uri.TryCreate` scheme verification.
- **Image Sanitization (Album Art & Clipboard):** C# decodes and re-encodes external/clipboard images strictly as PNG or JPEG with bounded dimensions and byte-size caps, explicitly rejecting `image/svg+xml` or XML payloads.
- **`.ics` Import Guardrails (Anti-Recurrence Bomb):** Enforce maximum `.ics` file size (`5 MB`), maximum imported event count (`2,000`), and bounded recurrence expansion horizons so malformed or malicious `RRULE` schedules cannot exhaust CPU or memory.

### 8.5 SQLite, At-Rest Encryption & Backup Import Security
- **Parameterized Queries Only:** 100% of SQLite operations use `SqliteCommand.Parameters`; any dynamic sorting uses an explicit column/direction allowlist (no string concatenation in SQL).
- **Transparent Windows DPAPI Encryption:** `scratchpad_notes.content`, `clipboard_history.text_content`, and saved clipboard image files are encrypted at rest via `ProtectedData.Protect(..., DataProtectionScope.CurrentUser)`. No extra master password is needed, while raw DB/image files copied off the user's Windows account remain unreadable.
- **Safe Backup Import:** JSON backup imports enforce strict schema & size validation, reject path traversal (`..`) on any referenced image paths, and re-validate File Shelf paths (existing local non-UNC paths only).

### 8.6 Clipboard & Notification Privacy
- **Password Manager Exclusion:** Clipboard capture inspects clipboard formats and skips any copy marked with `ExcludeClipboardContentFromMonitorProcessing` or `CanIncludeInClipboardHistory = 0` (used by Bitwarden, 1Password, KeePass, Windows Hello/OTP tools).
- **Ephemeral Notifications & Zero Sensitive Logging:** Third-party Windows notifications are held **in RAM only** (never persisted to SQLite). Diagnostic logs must never record clipboard contents, Scratchpad text, or notification message bodies.
- **Privacy Mode & Auto-Lock Clear:** One-click/hotkey **Privacy Mode** masks notification bodies and sensitive note previews during screen sharing; optional setting clears unpinned clipboard items on Windows session lock or after a configurable TTL.

### 8.7 Least Privilege (MSIX), Certificates & Supply-Chain Hygiene
- **Non-Elevated Execution:** MyPartner runs strictly under standard user privileges and never requests UAC elevation.
- **Minimal MSIX Capabilities:** `AppxManifest.xml` declares only `userNotificationListener` and `windows.startupTask`—no `internetClient`, no `broadFileSystemAccess`, and no `runFullTrust` expansion beyond the app's own host binary.
- **Certificate Hygiene:** Local self-signed dev certificates (`*.pfx`, `*.cer`, `*.pvk`) live outside tracked source or in gitignored local folders and are never committed to Git.
- **Mandatory Verification Gate:** Before shipping/completing milestones, run `npm audit`, `dotnet list package --vulnerable`, lockfile checks, and automated static scans confirming zero unsafe sinks (`dangerouslySetInnerHTML`, `innerHTML`, `eval`, `AddHostObjectToScript`, raw SQL concatenation).

---

## 9. Design Calls Made on User's Behalf

To keep the specification actionable and true to the non-intrusive philosophy, the following defaults/architectural calls were made on the user's behalf and can be adjusted anytime:
1. **Dedicated Settings Window:** The Island's Expanded view houses daily interactive controls (`Live`, `Focus`, `Agenda`, `Notes`, `Shelf`, `System`), while full configuration lives in a separate **Settings Window** opened from the gear icon or tray menu so the Island stays sleek.
2. **Safe System HUDs (No OS Patching):** MyPartner renders sleek Transient HUDs for volume/brightness/etc. via official Windows APIs without injecting DLLs into `Explorer.exe` to suppress Windows 11's built-in flyouts.
3. **File Shelf References + Native Drag-Out:** Files dropped onto the Shelf store path references and icons (not file copies) and support native `DoDragDrop` (`CF_HDROP`) dragging back out into any Windows app.
4. **Local Storage Location:** SQLite database and cached clipboard thumbnails live in the packaged app's `Windows.Storage.ApplicationData.Current.LocalFolder` (with a fallback to `%LOCALAPPDATA%\MyPartner\` only for unpackaged unit tests).
5. **Anti-Accidental-Trigger Timings:** Hover expansion uses a `220ms` debounce and mouse-leave collapse uses a `300ms` grace window (paused while typing or dragging), configurable in Settings.
6. **Multi-Activity Priority:** When more than 2 live activities run at once, Alarms/Critical alerts > Active Pomodoro/Timers > Playing Media > Imminent Agenda > Passive stats, with scroll/click cycling on the secondary bubble.
7. **File Shelf Drag Bounds:** File drag-over expansion is strictly limited to the visible Island pill bounds (and disabled while `Hidden`) so dragging browser tabs or using Windows 11 Snap Layouts at the top screen edge is never intercepted.
8. **`Hidden` & Fullscreen Precedence:** Fullscreen mode never gets visually interrupted (alarms/timers still chime audibly; summoning via `Ctrl+Alt+Space` auto-returns to `Hidden` on collapse). Manual `Hidden` suppresses HUDs and nudges, with an optional Settings toggle for critical Alarms to chime-only or briefly wake the Island.

---

## 10. What's Left to the Builder

When moving to implementation planning (`superpowers:writing-plans`), the builder decides:
- Exact solution/project layout (e.g., `src/MyPartner.Host` for .NET 9 WPF/Win32/WinRT and `src/MyPartner.UI` for Vite + React + TypeScript + Framer Motion).
- Packaging strategy between full MSIX (`WindowsAppSDK` / MSIX Packaging Project) vs. Sparse Package registration (`PackageManager.AddPackageByUriAsync` with `ExternalLocationUri`) plus a local self-signed dev certificate & registration script.
- Exact NuGet packages (e.g., `Microsoft.Web.WebView2`, `Microsoft.Data.Sqlite`, `NAudio` or raw Core Audio COM interop, `Ical.Net` or clean RFC 5545 parser, `Hardcodet.NotifyIcon.Wpf` or native `NotifyIcon`) and npm packages (`framer-motion`, `lucide-react`, `tailwindcss` or CSS modules).
- Exact Framer Motion spring constants (`stiffness`, `damping`, `mass`) tuned per state transition and 60–120fps performance profiling.
- Built-in gentle chime audio assets (Pomodoro/timer/alarm/wellness sounds).
- Phased delivery milestones, unit tests (bridge contracts, `.ics` parser, recurrence engine, SQLite repository, hit-rect math), and Windows 10/11 manual/UI verification steps.

---

## 11. Phase 2 Roadmap (Deferred — Separate Project)

After Phase 1 (MyPartner Core) ships and runs smoothly, **Phase 2** will be brainstormed and designed separately as an add-on intelligence layer (**J.A.R.V.I.S. AI Partner**):
- **Hybrid Offline + Online AI:** Offline local intent commands (start Pomodoro, add agenda, media/volume control) work without internet; when online, connects via the user's own **Gemini API key** (stored encrypted with Windows DPAPI and called strictly from the C# Host, never exposed to WebView2).
- **Voice & Text Interaction + Island Orb Visuals:** Animated J.A.R.V.I.S. waveform/orb inside the Dynamic Island with push-to-talk / hotkey activation, daily briefings, and tool calling routed through Phase 1's Host Command Dispatcher.
- **Strict AI Security Guardrails:** Clipboard contents, private notes, and bridged notifications are never sent externally unless explicitly queried by the user, and sensitive/destructive actions require explicit confirmation.
