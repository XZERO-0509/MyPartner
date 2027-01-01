# MyPartner Changelog

All notable changes, fixes, and releases for **MyPartner** are recorded in this file.

## [3.0.0.0] - 2027-01-01
### Added (Paket All-Rounder)
- **Per-App Volume Mixer (`CoreAudioInterop.cs`, `AudioBrightnessService.cs`, `SystemTab.tsx`):**
  - Native Windows Core Audio (`IAudioSessionManager2` / `ISimpleAudioVolume`) per-app volume sliders, active stream indicators, brand accent colors, and mute toggles directly in the Dynamic Island System tab.
- **Native WPF Desktop Widgets Layer (`DesktopWidgetsWindow.cs`, `AppearanceSection.tsx`, `App.xaml.cs`):**
  - Pure native WPF frosted-glass cards (`CornerRadius=22`, diagonal glass sheen, zero WebView2 overhead; 0 MB RAM when disabled) anchored strictly behind desktop windows at `HWND_BOTTOM` with `WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW` click-through when locked and drag-to-reposition Edit Mode when unlocked.
  - Includes **Greeting + Digital Clock & Live Vector Analog Clock Dial**, **Rounded-Square Art & Waveform Music Widget**, and **Compact Weather & Pill-Rounded System Monitor** (`CPU / RAM / BAT`). Automatically pauses during fullscreen games/videos.
- **On-Demand Full-Screen Kinetic Lyrics Stage (`KineticLyricsWindow.cs`, `KineticPosterComposer.cs`, `LiveTab.tsx`, `AppearanceSection.tsx`, `App.xaml.cs`):**
  - Pure native WPF full-screen lyrics engine driven by `CompositionTarget.Rendering` VSync (`60–144 fps`, frame-rate-independent exponential damping; 0 MB RAM when closed), automatically hiding the Dynamic Island, Aura, and Desktop Widgets while open.
  - Features Drapeo-inspired alternating **Hero Monument** & **Stacked Tower** poster compositions, dual parallax ghost watermark transitions, **4 selectable Looks** (`Kinetic Poster`, `Apple Sing`, `Minimal Studio`, `Vinyl Ambient`) × **4 Animations** (`Kinetic Pop`, `Word Glow`, `Typewriter`, `Cinematic Fade`), top-bar quick-switch pills + hotkeys (`L` / `A`, `Esc`, `Space`, `Left`/`Right`), **Settings → Appearance → Full-Screen Lyrics Stage** controls, and a sleek bottom **40-bar interactive vertical audio waveform scrubber pill**.
- **Drapeo Dynamic Island Media & Glass Polish (`AudioWaveformScrubber.tsx`, `LiveTab.tsx`, `island.css`, `IslandShell.tsx`, `ExpandedCard.tsx`):**
  - Upgraded the Now Playing card with a `74×74` rounded-square cover art, **36-bar interactive vertical audio waveform scrubber** (click & drag seeking + keyboard-accessible range input), and sleek monochrome transport controls.
  - Refined `.island-surface` obsidian liquid-glass rim sheen (zero CSS `backdrop-filter`) and tuned Framer Motion spring presets & tab transitions.
- **Send to Phone (Offline QR Local Wi-Fi Drop) (`LanDropSecurity.cs`, `LocalQrCodeGenerator.cs`, `LocalFileDropService.cs`, `ShelfTab.tsx`):**
  - Ephemeral `TcpListener`-based local RFC1918 Wi-Fi file sharing (no Admin/URLACL, zero cloud) with an offline zero-dependency ISO/IEC 18004 QR Code SVG generator.
  - Hardened with 256-bit CSPRNG constant-time tokens, RFC1918/loopback peer IP checks, symlink/reparse-point rejection, 2 GB size cap, `4`-slot concurrency cap, `5 s` header read timeout, header-injection-safe `Content-Disposition`, `nosniff`/`no-store`/`default-src 'none'` headers, 5-minute TTL auto-expiry, and max-3-download auto-revocation.
- **Clipboard Category Filter Tabs & Quick Timer Presets (`clipboardFilter.ts`, `ShelfTab.tsx`, `FocusTab.tsx`):**
  - Added `All / Text / Links / Images` filter tabs with live counts above Clipboard History and updated Focus quick timer pills to `5 / 10 / 25 / 45` minutes.
- **1-Click Desktop "Looks" Presets (`looksPresets.ts`, `AppearanceSection.tsx`):**
  - Added 5 coordinated visual presets (*Minimal Glass*, *Midnight Cyber*, *Cozy Lo-Fi*, *Pixel Retro*, *Clean Light*) syncing Island style, Aura/RGB halo, MP Workspace backdrop/theme, and Desktop Widgets theme.
- **Full 9-Language Localization (`translations.ts`):**
  - Localized all v3.0.0 UI labels across English, Bahasa Indonesia, 日本語, 한국어, 简体中文, Tiếng Việt, Español, Français, and Deutsch.

## [2.6.6.0] - 2026-12-31
### Fixed
- **Aura Window Random Position Bug (`IslandAuraWindow.cs`, `Win32Interop.cs`, `App.xaml.cs`):**
  - Replaced WPF `Hide()`/`Show()` and DPI-divided `Left`/`Top`/`Width`/`Height` writes (which drifted across multi-monitor/PerMonitorV2 setups and restored stale positions on re-show) with atomic Win32 `SetWindowPos` (`SWP_SHOWWINDOW` / `SWP_HIDEWINDOW` / `SWP_NOACTIVATE`) anchored strictly to `IslandWindow`'s live `GetWindowRect` physical bounds.
  - Set `WindowStartupLocation = Manual` (`-32000, -32000`), ordered startup so `IslandWindow` is placed before `IslandAuraWindow.Show()`, and added per-frame drift self-correction (`HasBoundsDrift`).
  - Added unit tests for `TryResolveAnchorBoundsPx` and `HasBoundsDrift` in `MediaSessionServiceTests.cs`.

## [2.6.5.0] - 2026-12-31
### Fixed (Critical — Windows Restart & Shutdown Hang)
- **Eliminated `Microsoft.Win32.SystemEvents` Deadlock during `WM_ENDSESSION` (`App.xaml.cs`, `SystemStatusService.cs`, `ClipboardWatcherService.cs`):**
  - Overrode `Application.OnSessionEnding` (setting `e.Cancel = false`) and added a dedicated fast OS-shutdown path so MyPartner never blocks Windows restart/shutdown/logoff under `ShutdownMode="OnExplicitShutdown"`.
  - Skipped synchronous `SystemEvents` unsubscription (`DisplaySettingsChanged`, `PowerModeChanged`, `SessionSwitch`) during `WM_ENDSESSION` to eliminate the classic .NET/WPF hidden-window lock deadlock.
- **Immediate Hook Release & Non-Blocking Parallel Teardown (`App.xaml.cs`, `SystemStatusService.cs`, `AudioBrightnessService.cs`, `PrivacyIndicatorService.cs`, `WebViewBridgeHost.cs`, `IslandWindow.xaml.cs`, `SettingsWindow.xaml.cs`, `AiStudioWindow.xaml.cs`):**
  - Added `UnhookKeyboardHookImmediate()` to release the global `WH_KEYBOARD_LL` hook in `< 1 ms` on session ending or exit.
  - Added `Dispose(fastShutdown: true)` / `PrepareFastShutdown()` paths to skip multi-second WMI, watcher, and WebView2 drain waits during OS shutdown, and reduced normal Tray-Quit teardown from ~12–18 s sequential waits to a single bounded 600 ms parallel wait.
  - Lowered `WmiBrightnessEventSubscription` polling timeout from `1000 ms` to `250 ms` (default join `350 ms`).
  - Flushed SQLite connection pool (`SqliteConnection.ClearPool`) before closing `_dbConnection` and guarded `OnExit` for idempotency.

## [2.6.4.0] - 2026-12-26
### Fixed
- **Expanded Dynamic Island Corner Clipping (`IslandShell.tsx`):**
  - Removed Framer Motion `layout` projection from the primary outer shell so transitions between compact pill and expanded card no longer distort `border-radius` into giant elliptical/oval corners; replaced with a smooth non-layout spring entrance on the inner content wrapper (`scale`, `y`, `opacity`) honoring the configured `AnimationFeel`.
- **ExpandedCard Header & Corner Utility Fit (`ExpandedCard.tsx`):**
  - Widened `ExpandedCard` from `w-[456px]` to `w-[476px]`, tightened tab/utility padding so all 6 tabs and all 5 utility buttons (`Command Palette`, `Privacy Mode`, `Pin`, `Settings`, `Collapse`) fit without clipping, and inset the bottom-right `Translate` & `Calculator` buttons (`bottom-2.5 right-3`) cleanly inside the `28px` rounded corner.

## [2.6.3.0] - 2026-12-26
### Fixed (Maintenance Audit)
- **Live Captions `.srt` Export in WebView2 (`HostCommandDispatcher.cs`, `DocumentExportService.cs`, `types.ts`, `LiveCaptionsWorkspaceView.tsx`):**
  - Routed `.srt` subtitle export through the native Windows `SaveFileDialog` (`ai:exportDocument` with `format: "srt"`, UTF-8 without BOM) instead of `<a download>`, which WebView2 blocks — keeping browser fallback only outside WebView2.
- **MP Workspace Light-Mode Contrast (`LiveCaptionsWorkspaceView.tsx`, `NotebooksWorkspaceView.tsx`):**
  - Converted remaining hardcoded `border-white/10`, `bg-white/10`, and dark-only sky selection states outside the dark OBS preview stage into theme-aware Light/Dark classes.

### Improved (Performance & Power Efficiency)
- **Soundscape `AudioContext` Auto-Suspend (`soundscapeEngine.ts`):**
  - Automatically suspends the WebView2 `AudioContext` 220 ms after stopping/emptying all channels so the OS audio thread is released when silent while keeping fade-out transitions click-free.
- **Zero Idle Wakeups & Lower IPC Overhead (`NotificationBridgeService.cs`, `MediaSessionService.cs`, `FullscreenDetector.cs`, `LiveTab.tsx`):**
  - `NotificationBridgeService` now sleeps indefinitely with zero periodic WinRT polls while disabled and wakes immediately when re-enabled.
  - `MediaSessionService` waits on a playback signal with zero wakeups while idle/paused/stopped and syncs live playback position every 3 s (instead of 1 s), cutting IPC traffic by ~67%.
  - `FullscreenDetector` caches foreground window `className` and `processName` per `(hwnd, pid)` to avoid repeated `OpenProcess` / process-image queries every second.
  - `LiveTab` paces its local progress timer at 1000 ms when lyrics are collapsed (200 ms when expanded) instead of re-rendering at 10 Hz continuously.

## [2.6.2.0] - 2026-12-22
### Fixed (HUD Contrast & Visibility)
- **MP Workspace HUD Chrome Backing Floor (`studio.css`, `AiStudioApp.tsx`):**
  - Separated `.studio-pill` and `.studio-chrome-layer` (top header window controls, left vertical rail, and bottom switcher pill) from the ultra-transparent main canvas alpha/opacity sliders, enforcing a readable frosted backing floor (`--studio-chrome-alpha` ≥ `0.80` Light / `0.74` Dark; `0.62`/`0.60` in Stealth Mode) and crisp icon contrast (`text-zinc-900` Light / `text-zinc-100` Dark with subtle surface chips).
  - Added subtle adaptive text-shadow legibility guards when the central canvas is in ultra-low-alpha mode (`data-studio-low-alpha="true"`).
- **Light-Mode Transcript Feed Button Contrast (`LiveCaptionsWorkspaceView.tsx`):**
  - Replaced dark-only button classes on Copy All, Export SRT, To Document, and Clear buttons with theme-aware Light/Dark styling.
- **Dynamic Island Corner Triggers (`ExpandedCard.tsx`):**
  - Raised Translate & Calculator corner trigger visibility from `opacity-40` to `opacity-75` with subtle translucent button backing so they stay discreet yet always clearly visible.

## [2.6.1.0] - 2026-12-22
### Improved & Fixed
- **Dynamic Live Weather Deduplication (`LiveTab.tsx`, `MorningBriefingCard.tsx`):**
  - Hid the redundant bottom weather summary row whenever **Morning Briefing** is expanded (rendering a clean, full-width 2-column `Live Captions` + `MP Workspace ↗` quick action bar instead), and automatically restored it when Morning Briefing is dismissed so weather is always shown exactly once.
  - Made the Morning Briefing greeting + weather header clickable to open **MP Workspace → Weather** directly.
- **Morning Briefing Duplicate `"All tasks done"` Fix (`MorningBriefingCard.tsx`, `translations.ts`):**
  - Added localized `'briefing.tasksTitle'` across all 9 UI languages so the right summary card header displays **`TASKS`** (matching **`AGENDA`**) instead of repeating `"All tasks done"` twice.
- **Expanded Card Bottom-Right Corner Clearance (`ExpandedCard.tsx`):**
  - Added bottom scroll padding (`pb-7`) when the corner Translate & Calculator micro-triggers are visible so scrolled buttons like `MP Workspace ↗` no longer overlap them.

## [2.6.0.0] - 2026-12-22
### Added & Hardened
- **Self-Contained `.exe` Installer & Uninstaller (`packaging/MyPartner.iss`, `packaging/Build-Installer.ps1`, `build-installer.cmd`, `packaging/Register-HybridIdentity.ps1`):**
  - Added Inno Setup 6 installer generating `MyPartner-Setup-x64.exe` (self-contained `.NET 9`, no SDK/Node.js/Developer Mode required), `MyPartner-Portable-x64.zip`, and `SHA256SUMS.txt`.
  - Automatically registers `unins000.exe` in **Windows Settings → Apps → Installed Apps**, cleanly removes shortcuts, startup Registry entries, and optional hybrid MSIX identity while preserving `%LOCALAPPDATA%\MyPartner` user data.
- **Built-in GitHub Releases Auto-Updater (`AppUpdateModels.cs`, `AppUpdateService.cs`, `LiveTab.tsx`, `DataBackupSection.tsx`):**
  - Periodic background update checks with **Update Now** / **Ask Me Later** banner and **Ask me first** vs **Auto-Update** toggle in Settings.
  - Hardened updater to enforce fail-closed `SHA256SUMS.txt` verification, post-redirect HTTPS GitHub host allowlisting, and `.exe` filename validation before execution.
- **Dual-Mode Start with Windows (`StartupTaskService.cs`):**
  - Supports WinRT `StartupTask` when packaged and seamlessly falls back to `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` for standalone `.exe` installs.
- **Hardened GitHub Actions Release Pipeline & Documentation (`.github/workflows/release.yml`, `.gitignore`, `README.md`):**
  - Fixed CI/CD expression injection by passing untrusted workflow inputs through `env:` with strict SemVer regex validation; isolated `publish-release` job with least-privilege permissions (`contents: read` at workflow level, `contents: write` only on `publish-release`) using official `gh release create`.
  - Added strict `$Version` regex validation in `packaging/Build-Installer.ps1` and expanded `.gitignore` to block `.env`, certificates, databases, large AI models, and release binaries.
  - Updated `README.md` across all 4 languages (`EN`, `ID`, `JA`, `VI`) for v2.6.0.

## [2.5.6.0] - 2026-12-21
### Fixed
- **Live Auto-Transcript Accuracy Overhaul:** Restored full Whisper context (removed `.WithAudioContextSize(768)`), disabled Vulkan flash attention (`UseFlashAttention = false`), added dual-tier Beam Search final / Greedy interim decoding, `StreamingResampler16k` Butterworth anti-aliased resampler with PCM24/32 support, and lossless finals.

## [2.5.5.0] - 2026-12-20
### Added
- **Studio-Grade 7-Channel Focus Soundscape Mixer (`Focus`):** Replaced harsh noise synthesis with seamless equal-power crossfaded stereo buffers across **Rain**, **Brown**, **White**, **Café**, **Lo-Fi**, **Relaxation**, and **Jazz**, with independent per-channel volume sliders.
- **Connected Bluetooth Battery Indicators:** Added live Bluetooth device battery reporting across **System Tab**, **Live Tab**, and the collapsed **Idle Pill**.

## [2.5.4.0] - 2026-12-20
### Improved (Performance & Memory)
- Reduced RAM and background CPU footprint via Workstation GC (`GC.ConserveMemory=7`), `ProcessMemoryTrimmer`, WebView2 `MemoryUsageTargetLevel.Low`, Toolhelp32 music detector, cached `SchedulerService`, adaptive `SystemStatusService` / hit-test timers, and aura window `Hide()`.

## [2.5.3.0] - 2026-12-19
### Improved
- Eliminated steady-state live auto-transcript latency on GPU/CPU pipelines.

## [2.5.2.0] - 2026-12-19
### Improved & Fixed
- Improved Whisper automatic language detection accuracy and optimized CPU/RAM usage during live captioning.

## [2.5.1.0] - 2026-12-19
### Added
- Configurable live subtitle cadence: **word / N-word** display vs **sentence** display with 3–5 second silence pause splitting.

## [2.5.0.0] - 2026-12-19
### Added
- **Live Auto-Transcript, Bilingual Auto-Subtitle & OBS/TikTok Overlay Studio:** Local Whisper.net speech-to-text with live translation and a Spotify-style transparent browser overlay served strictly on `127.0.0.1` for OBS Studio, TikTok Live, and YouTube Live.

## [2.4.0.0] - 2026-12-18
### Added
- **Audio Output Switcher, Bluetooth Battery, Focus Soundscape, Command Palette & Morning Briefing** across Dynamic Island and MP Workspace.

## [2.3.0.0] – [2.3.6.0] - 2026-12-18
### Added & Fixed
- Distinct seamless single-piece **Notch** geometry, smooth scrolling across Settings & MP Workspace, **Beat-Reactive Album Aura**, soft luminous rotating **Gemini RGB Halo** (auto-hidden when expanded or in full idle, slimmer 50% radius, active when a music app is open), and full verification of all Surface, Idle Display, and Workspace settings.

## [2.2.2.0] - 2026-12-17
### Improved (UI/UX Pro Max Visual & Ergonomics Overhaul)
- **Design Tokens, Keyboard Accessibility & Reduced Motion (`studio.css`, `island.css`, `settings.css`):**
  - Added semantic Light/Dark surface tokens (`.studio-subcard`, `.studio-card-interactive`, `--studio-focus-ring`, `--studio-divider`), smooth tab-enter keyframes (`.studio-view-enter`, `.settings-section-enter`), global high-contrast `:focus-visible` keyboard focus rings, and `@media (prefers-reduced-motion: reduce)` guards across all three windows while preserving zero `backdrop-filter`.
- **MP Workspace Shell & 5 Views (`AiStudioApp.tsx`, `GlassAppearancePopover.tsx`, `WeatherWorkspaceView.tsx`, `NotebooksWorkspaceView.tsx`, `AgendaWorkspaceView.tsx`, `TranslatorStudioView.tsx`, `DocumentStudioView.tsx`):**
  - Added `Ctrl+1`–`Ctrl+5` workspace view shortcuts, `Ctrl+K` quick notebook search focus, `Escape` popover dismiss, bottom pill icons, and smooth view transitions.
  - Upgraded the Weather dashboard with a prominent Hero display (`text-5xl`), current-hour card highlight, AQI/Humidity progress bars, and UV spectrum indicator; unified Light/Dark card contrast and interactive lift across Topic Notebooks, Agenda rows, Translator swap controls, and Document Markdown Editor/Preview.
- **Dynamic Island & Settings (`IslandShell.tsx`, `ExpandedCard.tsx`, `LiveTab.tsx`, `SettingsApp.tsx`, `SettingControls.tsx`, `AppearanceSection.tsx`):**
  - Added a spring-animated `layoutId="island-tab-pill"` sliding indicator in Dynamic Island's tab bar, idle weather pill separator, richer Settings sidebar with active sky indicator, dynamic gradient-filled sliders, and an atmospheric desktop preview stage in Appearance settings.

## [2.2.1.0] - 2026-12-07
### Added & Changed
- **MP Workspace Full Parent-Language Sync (`workspaceTranslations.ts`, `translations.ts`, `AiStudioApp.tsx`, `WeatherWorkspaceView.tsx`, `NotebooksWorkspaceView.tsx`, `AgendaWorkspaceView.tsx`, `TranslatorStudioView.tsx`, `DocumentStudioView.tsx`, `GlassAppearancePopover.tsx`, `LiveTab.tsx`, `AiSettingsSection.tsx`):**
  - Localized all 5 MP Workspace views, Glass Popover, Island weather mini-card, and Weather/Workspace Settings sections to dynamically follow `settings.language` across all 9 supported languages (`en`, `id`, `ja`, `ko`, `zh`, `vi`, `es`, `fr`, `de`).
- **Idle Dynamic Island Weather & Temperature Display (`HostSettingsSnapshot.cs`, `types.ts`, `IslandShell.tsx`, `AppearanceSection.tsx`, `AiSettingsSection.tsx`):**
  - Added the `idleShowWeather` setting (available under both **Appearance** and **MP Workspace & Weather** settings) and miniature pill preview so users can display the live weather icon and current temperature (`°C` / `°F`) inside the collapsed Dynamic Island pill when idle.
- **Translation & Snip OCR Accuracy Fix (`KeylessTranslatorService.cs`, `OfflineOcrHelper.cs`, `AiOrchestratorService.cs`, `TranslatorStudioView.tsx`, `AiQuickOverlay.tsx`):**
  - Switched Google `gtx` requests to HTTP `POST` (`application/x-www-form-urlencoded; charset=utf-8`), added complete mapping for all 79+ supported languages including style presets (`Japanese Keigo`, `Formal Indonesian`, `Academic English`), guarded raw ISO validation against English words (`Latin`, `Czech`, `Welsh`), preserved paragraph/sentence boundaries during chunking, added `clients5` Google neural fallback + script-aware MyMemory sub-chunking with warning rejection, and improved Windows Snip OCR with small-crop Fant upscaling, source-language engine prioritization, CJK inter-glyph space cleanup, and clean `> **OCR:**` preview output.

## [2.2.0.0] - 2026-12-07
### Added & Changed
- **Rebranded *AI Studio* → `MP Workspace` (`AiStudioWindow.xaml`, `studio.html`, `AiStudioApp.tsx`, `TrayIconManager.cs`, `AiSettingsSection.tsx`):**
  - Removed all API-key-dependent AI chat tiers and model selectors from MP Workspace, Dynamic Island, and Settings in favor of instant, zero-API-key tools across **5 focused Workspace tabs**: **Weather**, **Notebooks**, **Agenda**, **Translate**, and **Documents**.
- **Super-Complete Animated Weather (`WeatherService.cs`, `WeatherModels.cs`, `WeatherWorkspaceView.tsx`, `WeatherAnimationCanvas.tsx`, `studio.css`, `LiveTab.tsx`):**
  - Integrated free Open-Meteo Forecast, Air Quality (`US AQI`, `PM2.5`, `PM10`), Open-Meteo City Search, and automatic IP geolocation (`ipwho.is`) with 24-hour hourly & 7-day forecasts, wind/gusts/direction, UV index, humidity, precipitation, pressure, visibility, and sunrise/sunset.
  - Added GPU-composited animated weather sky layers (sunbeams/moon & twinkling stars, drifting clouds, slanted rain & drizzle, thunderstorm clouds + subtle lightning flashes, drifting fog, and falling snow) preserving zero CSS `backdrop-filter` glass transparency, plus a compact Live Weather card in Dynamic Island.
- **Instant Keyless Translator (`KeylessTranslatorService.cs`, `AiOrchestratorService.cs`, `TranslatorStudioView.tsx`, `AiQuickOverlay.tsx`):**
  - Switched translation (`ai:translate`) to Google Translate public `gtx` endpoint + automatic MyMemory fallback, with Windows OCR support for Screen-Snip translations and zero API key setup required.
- **NotebookLM-Style Topic Notebooks (`MyPartnerDatabase.cs` Schema v3, `NotebookRepository.cs`, `NotebookHostService.cs`, `NotebooksWorkspaceView.tsx`):**
  - Added SQLite Schema v3 tables (`notebooks`, `notebook_sources`) for organizing local topic files (`PDF`, `DOCX`, `XLSX`, `PPTX`, code, text, images), DPAPI-encrypted Markdown notes, and verified `http/https` web links per topic — with grid/list view, search, custom cover images, file previews, 1-click shell open/reveal, and Island Scratchpad note promotion.
- **Full-Screen Agenda & Standalone Document Studio (`AgendaWorkspaceView.tsx`, `DocumentStudioView.tsx`):**
  - Added full Agenda + Checklist management with `.ics` import and document schedule scanning inside MP Workspace, and local Markdown templates (`Summary`, `Study Guide`, `Excel Table`) with native `.pdf`, `.docx`, `.xlsx` export.

## [2.1.6.0] - 2026-12-07
### Fixed
- **Stop Chat Tab From Re-Triggering Screenshot Snip (`AiStudioApp.tsx`, `ChatResearchView.tsx`):**
  - Consumed `snipTriggerCount` cleanly with `lastConsumedSnipTriggerRef` and reset `pendingChatSnipTrigger` back to `0` (`onSnipTriggerConsumed`) so switching away from **Chat** (to **Translate** or **Document**) and clicking back into **Chat** never re-fires `ai:captureSnip`.
- **Automatic Gemini 3.x/4.x Chat Fallback, Active Default Models & Live Model Filtering (`GeminiAiProvider.cs`, `AiProviderRouter.cs`, `AiTierResolver.cs`, `HostSettingsSnapshot.cs`, `types.ts`, `AiCapabilitiesPopover.tsx`):**
  - Updated default Gemini model from deprecated `gemini-2.5-flash` (which returns HTTP 404 for new Free Tier API keys) to `gemini-3.5-flash`, and added automatic pre-token fallback across active chat models (`gemini-3.6-flash`, `gemini-3.5-flash`, `gemini-3.5-flash-lite`, `gemini-4-hydrogen`, `gemini-3.1-flash-lite`) whenever Gemini returns HTTP `404` or `429`.
  - Excluded non-chat models (`-tts`, `image`, `lyria`, `transcribe`, `robotics`, `deep-research`, `nano-banana`, `antigravity`, `omni`, `computer-use`) in `ListLiveModelsAsync` and updated `TestConnectionAsync` to run a live `generateContent` quota probe across fallback candidates.
  - Updated `AiTierResolver` preference ordering so Free Tier `everyday` and `deep` tiers prefer working `gemini-3.5-flash-lite` / `gemini-3.6-flash` ahead of quota-zero preview/tier-limited models.
- **Translator, Quick Overlay & API Key Save UX (`TranslatorStudioView.tsx`, `AiQuickOverlay.tsx`, `AiSettingsSection.tsx`):**
  - Added `"Menerjemahkan..."` loading status, `Ctrl+Enter` shortcut, and a `"Buka Settings"` action button on translation errors in **Translator Studio**; handled `!res.ok` rejections in **AI Quick Overlay**; and labeled the Gemini API key **Save** button with `Enter`-to-save support in Settings.

## [2.1.5.0] - 2026-12-07
### Fixed
- **Visible Actionable AI Error Banners & Stable Stream Subscription (`AiStudioApp.tsx`, `ChatResearchView.tsx`, `TranslatorStudioView.tsx`, `DocumentStudioView.tsx`):**
  - Replaced `streamingRequestId` state in the `hostBridge.subscribe` dependency array with `activeRequestIdRef` so WebView push listeners no longer tear down and re-subscribe mid-stream.
  - Handled `ai:streamDelta` `errorCode`/`errorMessage` payloads and failed `hostBridge.send` responses (`!res.ok`) across Chat, Translate, and Document views — rendering a clear `role="alert"` card with **"Buka Settings"** and **"Ambil API Key Gratis"** actions instead of clearing `"Thinking..."` silently.
- **Actionable Cloud+Ollama Failover Messages, Gemini 3/4 Thinking Config & Thought Part Filtering (`AiProviderRouter.cs`, `GeminiAiProvider.cs`, `AiOrchestratorService.cs`, `AiTierResolver.cs`):**
  - Caught offline Ollama socket failures during automatic failover (`AiProviderRouter`) to surface clear Indonesian diagnostics when a Gemini API key is missing or both cloud and local providers are unreachable.
  - Updated `GeminiAiProvider` to send `thinkingConfig.thinkingLevel` (`low`/`medium`/`high`) for Gemini 3/4 models (keeping `thinkingBudget` for Gemini 2.5), ignore `thought: true` reasoning parts during SSE streaming, and emit explicit `empty_response` errors from `AiOrchestratorService` instead of silent blank completions.
  - Updated `GeminiAiProvider.DefaultPresetModels` and `AiTierResolver.ResolveGeminiTiers` to recognize `gemini-3.6-flash`, `gemini-3.8-flash`, `gemini-4-hydrogen`, `gemini-4-neon`, `gemini-4-argon`, and `gemini-4-carbon`.

## [2.1.4.0] - 2026-12-07
### Fixed
- **Permanent Fix for Dynamic Island Typing Focus Flicker (`IslandWindow.xaml.cs`, `ExpandedCard.tsx`, `NotesTab.tsx`):**
  - Replaced forced `SetFocus(IslandWebView.Handle)` and mid-interaction `ReleaseFocus()` kickbacks with native Win32 activation lifecycle tied to `ExpandedCard` bounds: clearing `WS_EX_NOACTIVATE` cleanly when expanded so clicking into any input (**Notes**, **Mini Checklist**, **Agenda**, **Focus**, **AI Quick Overlay**) activates natively on the first click without blurring Chromium's active DOM caret or bouncing foreground focus back to Chrome, and restoring `WS_EX_NOACTIVATE` + previous foreground app politely when collapsed.
  - Added `autoFocus` on the **Notes** scratchpad `<textarea>` when switching to **Edit** or creating a new note.

## [2.1.3.0] - 2026-12-07
### Fixed & Added
- **Dynamic Island Keyboard Focus & Typing Fix Across All Tabs (`Win32Interop.cs`, `IslandWindow.xaml.cs`, `islandStore.ts`, `ExpandedCard.tsx`):**
  - Fixed the bug where clicking `<input>` or `<textarea>` fields inside Dynamic Island tabs (**Notes**, **Mini Checklist**, **Agenda**, **Focus**, **Language Picker**) immediately blurred and lost keyboard focus when switching away from another foreground window.
  - `IslandWindow.RequestFocus()` now clears `WS_EX_NOACTIVATE`, attaches thread input via `AttachThreadInput`, brings the host HWND to foreground, and focuses the WebView2 HWND directly via `Win32Interop.SetFocus(IslandWebView.Handle)` (without triggering WebView2 `MoveFocus(Programmatic)`), while `ExpandedCard` acquires focus eagerly in pointer-down/focus capture phases and syncs `hostFocusLost` cleanly on deactivation.
- **Semi-Frosted Liquid Bubble Glass Texture Mode for AI Studio (`studio.css`, `AiStudioApp.tsx`, `GlassAppearancePopover.tsx`, `AiSettingsSection.tsx`, `HostSettingsSnapshot.cs`, `AiStudioWindow.xaml.cs`):**
  - Added the new **`Bubble`** frosted glass texture mode (plus distinct satin **`Acrylic`** and soft atmospheric **`Mica`** textures) with multi-layered specular iridescence, glossy dome borders, and higher semi-opaque readability density (`0.42–0.94`) for users who prefer textured frosted glass over full transparency — still adhering strictly to zero CSS `backdrop-filter`.

## [2.1.2.0] - 2026-12-07
### Fixed
- **True OS Per-Pixel Alpha Transparency via `WebView2CompositionControl` (`AiStudioWindow.xaml`, `AiStudioWindow.xaml.cs`, `WebViewBridgeHost.cs`, `studio.css`, `AiStudioApp.tsx`):**
  - Switched `AiStudioWindow` from `HwndHost`-based `WebView2` (`AllowsTransparency="False"`) to WPF `AllowsTransparency="True"` + Visual-Hosted `WebView2CompositionControl` + 8-direction invisible `<Thumb>` resize borders and work-area-aware custom maximize. This renders true per-pixel alpha transparency across floating capsules with zero rectangular outer backdrop even when Windows Settings → *Transparency effects* (`EnableTransparency`) is disabled (`0`).
  - Generalized `WebViewBridgeHost` to `IWebView2` and applied `DefaultBackgroundColor` both pre- and post-initialization so `WebView2CompositionControl` never paints an opaque frame, while keeping `.studio-shell` unconditionally transparent regardless of stored `aiStudioBackdrop`.

## [2.1.1.0] - 2026-12-07
### Fixed & Improved
- **True Floating Transparent Glass (Zero Outer Solid Box) (`AiStudioWindow.xaml`, `AiStudioWindow.xaml.cs`, `Win32Interop.cs`, `studio.css`, `AiStudioApp.tsx`, `GlassAppearancePopover.tsx`):**
  - Switched default AI Studio backdrop from rectangular Windows `Acrylic` to floating `clear` (`DWMSBT_NONE` + `DWMWCP_DONOTROUND` + `DWMWA_COLOR_NONE` on Windows 11, and `ACCENT_DISABLED` with `0` tint on Windows 10), paired with `.studio-shell[data-studio-backdrop='clear']` transparency so only the floating glass capsules (`top bar`, `left rail`, `central canvas`, `bottom dock`) render over desktop/apps with zero solid outer box behind gaps.
  - Tuned `.studio-popover` opacity to crisp elevated obsidian (`#16171a`) so dropdown text stays 100% legible over transparent glass.
- **1-Click Free Gemini API Key Onboarding (`AiCapabilitiesPopover.tsx`, `AiSettingsSection.tsx`):**
  - Added an **"Ambil API Key Gratis"** action directly in the locked tier prompt (inside `AiStudio`) opening Google AI Studio (`https://aistudio.google.com/apikey`), plus a **"Copy Free Key URL"** shortcut in `AiSettingsSection.tsx`, clarifying that no in-app Google sign-in is required to unlock Flash & 2.5 Pro tiers.

## [2.1.0.0] - 2026-12-06
### Added & Redesigned
- **VisionOS Spatial Frosted Glass UI & Light/Dark Polarity (`AiStudioApp.tsx`, `studio.css`, `AiStudioWindow.xaml.cs`, `ChatResearchView.tsx`, `TranslatorStudioView.tsx`, `DocumentStudioView.tsx`):**
  - Redesigned **AI Studio** around floating glass capsules — top header pill with Quick Ask bar and `Light | Dark` theme switch, vertical left workspace/tool rail, `28px` rounded central frosted glass canvas with VisionOS Bento quick-launch cards, and floating bottom workspace switcher (`Chat`, `Translate`, `Document`, `+`).
  - Added native Windows DWM Light/Dark frosted glass polarity (`setTheme`) alongside independent **Window Background Opacity (`0%–100%`)**, **Text & UI Opacity (`15%–100%`)**, **`Acrylic` / `Mica` / `Clear`** materials, and 1-click **Stealth Mode**.
- **Subscription & Device-Aware Tiered AI Selector (`AiTierResolver.cs`, `AiOrchestratorService.cs`, `AiCapabilitiesPopover.tsx`, `AiSettingsSection.tsx`):**
  - Automatically probes the user's configured Gemini API key (`ListLiveModelsAsync`), OpenAI-Compatible endpoint, or local Ollama instance (`api/tags` parameter sizes) to populate 4 capability tiers — **Otomatis** (`Beradaptasi dengan kebutuhan...`), **Bantuan sehari-hari**, **Analisis lebih dalam**, and **Kode & tugas rumit** — showing crisp lock states (`🔒`) with actionable setup guidance when a subscription/local model tier is not yet available on the device, paired with a collapsible **Tingkat penalaran** selector (**Rendah** / **Menengah** / **Tinggi**) and an expandable **Provider & Kustom** drawer.

## [2.0.1.0] - 2026-12-06
### Fixed & Improved
- **True DWM Glassmorphism, Zero Double Caption Buttons & Stealth Mode (`AiStudioWindow.xaml.cs`, `Win32Interop.cs`, `AiStudioApp.tsx`, `studio.css`, `GlassAppearancePopover.tsx`):**
  - Cleared WPF `HwndSource.CompositionTarget.BackgroundColor = Colors.Transparent` and stripped `WS_CAPTION | WS_SYSMENU` cleanly so native Windows minimize/maximize/close buttons no longer paint behind custom React controls and background desktop/windows remain clearly visible through the glass.
  - Added independent **Window Background Opacity (`0%–100%`)**, **Text & UI Opacity (`15%–100%`)**, 3 DWM glass materials (**`Acrylic`**, **`Mica`**, and ultra-transparent **`Clear`**), and a 1-click **Stealth Mode** toggle (`Workspace` discreet title + low-opacity overlay) so AI Studio stays clean and unobtrusive.
  - Replaced fixed sidebars inside AI Studio with a compact 40px top switcher pill (`Chat` | `Translate` | `Document`), a collapsible session history drawer, and airy translucent panes.
- **Full AI Capabilities & Live Model Switching (`GeminiAiProvider`, `OpenAiCompatibleProvider`, `OllamaLocalProvider`, `AiOrchestratorService`, `AiCapabilitiesPopover.tsx`, `AiSettingsSection.tsx`):**
  - Added `ai:listProviderModels` live model fetching plus curated presets and free-text custom model input (e.g. `gemini-2.5-flash`, `gemini-2.5-pro`, `gemini-3-flash-preview`, `gpt-4o`, `deepseek-chat`, `neon`, `gemma3:4b`).
  - Added **Thinking Depth** (`Off` / `Low` / `Medium` / `High`), **Temperature (`0.0–1.5`)**, **Max Output Tokens (`512–8192`)**, **AI Persona** (`Default`, `Concise`, `Study Tutor`, `Senior Coder`, `Academic`, `Japanese Sensei`), and **Custom System Instructions**.

## [2.0.0.0] - 2026-12-06
### Added
- **Phase 2A — AI Partner, Universal Translator, Screen-Snip Vision & Glassmorphism AI Studio (`AiStudioWindow`, `AiQuickOverlay`, `AiProviderRouter`, `DocumentExportService`, `SelectToTranslateService`, `ScreenSnipService`):**
  - **Multi-Provider AI Engine & Auto-Offline Failover:** Added **Google Gemini** (`x-goog-api-key` header auth, streaming, Vision, native `google_search` Web Research citations), **OpenAI-Compatible** endpoints (SSRF-guarded `BaseUrl` + localhost LM Studio support), and **Ollama Local** (`127.0.0.1` loopback-pinned). In `Auto-Offline` mode, network drops or unreachable cloud endpoints automatically fail over pre-token to local Ollama (and surface a warning banner if Web Research is queried offline).
  - **All-World-Languages Universal Translator & `Select-to-Translate` (`Ctrl+Alt+T`):** Searchable catalog of ~80+ world languages + free-text custom target/register field (`Japanese Keigo (敬語)`, `Academic English`, etc.) and tone presets, plus clipboard-preserving `Ctrl+Alt+T` quick capture from any foreground Windows app without polluting Clipboard History.
  - **`Screen-Snip Vision` (`Ctrl+Alt+S`) & Offline Windows OCR Fallback:** Multi-monitor DPI-aware drag-to-capture overlay (`ImageSanitizer` RAM PNG bounding/stripping), routed directly to Vision-capable models or automatically backed by Phase 1 multi-language offline Windows `OcrEngine` when offline or text-only models are active.
  - **Ultra-Lightweight Transparent Glassmorphism `AiStudioWindow` (`studio.html`):** Frameless native Windows 11 DWM `Acrylic` / `Mica` composition (`WindowChrome` + `transparentBackground: true`, Windows 10 `AccentPolicy` fallback, zero scrolling CSS `backdrop-filter: blur()`), Glass Opacity slider (`55%–100%`), Always-on-Top Pin toggle, `Chat & Research`, `Translator Studio`, `Document Studio`, DPAPI-encrypted `ai_sessions`/`ai_messages`/`ai_provider_secrets` (SQLite v2, excluded from `BackupService`), and 1-click confirmed MyPartner actions (`Save to Notes`, `Add to Agenda`, `Add Checklist`, `Start Pomodoro`).
  - **Native Document Export Engine (`.pdf`, `.docx`, `.xlsx`):** Export summaries, translations, and study guides natively via OS `SaveFileDialog` to **`.pdf`** (script-disabled WebView2 `PrintToPdfAsync` with crisp CJK Kanji/Kana fidelity), **`.docx`** (OpenXML Word), and **`.xlsx`** (OpenXML Excel with frozen headers and CWE-1236 formula-injection neutralization).
  - **Dynamic Island Quick AI Overlay (`Ctrl+Alt+A`):** Bottom-right micro-trigger beside the Hidden Calculator (`ExpandedCard`) with ephemeral `AI` / `Translate` / `Snip` modes and 1-click `↗ Studio` session promotion, plus full **Settings → AI Partner & Offline** configuration and 9-language localization.

## [1.1.8.0] - 2026-12-04
### Added
- **Hidden Daily Calculator — Standard, Scientific & Programmer BIN/OCT/DEC/HEX (`calculatorEngine.ts`, `CalculatorPanel.tsx`, `ExpandedCard.tsx`, `islandStore.ts`, `GlobalHotkeyManager.cs`, `HostSettingsSnapshot.cs`, `App.xaml.cs`, `translations.ts`):**
  - Added a subtle bottom-right micro-trigger inside `ExpandedCard` (`opacity-25`, brightening on hover/focus) and global hotkey `Ctrl+Alt+C` (`HotkeyAction.Calculator`, configurable in **Settings → Behavior & Monitors** and toggleable in **Settings → Modules**) that opens a sleek compact calculator without cluttering the 6-tab navigation bar.
  - Built a 100% offline, custom recursive-descent expression evaluator (zero `eval` / `new Function`) supporting **Standard** daily math, **Scientific** (`DEG/RAD`, trig, `log/ln`, `√`, powers, `n!`, `π`, `e`, implicit multiplication), and **Programmer** (`QWORD` 64-bit / `DWORD` 32-bit / `WORD` 16-bit / `BYTE` 8-bit `BigInt` bitwise `AND`/`OR`/`XOR`/`NOT`/`<<`/`>>`/`MOD` with live clickable 4-row `HEX`/`DEC`/`OCT`/`BIN` conversion and radix-gated keypad), plus full keyboard/numpad input, 1-click Copy, and 10-entry session history.
  - Localized across all 9 UI languages (`en`, `id`, `ja`, `ko`, `zh`, `vi`, `es`, `fr`, `de`).

## [1.1.7.0] - 2026-12-03
### Added
- **1-Command Instant Uninstaller (`uninstall.cmd`, `packaging/Uninstall-MyPartner.ps1`, `AppxManifestTests`, `README.md`):**
  - Added `uninstall.cmd` and `packaging/Uninstall-MyPartner.ps1` to cleanly stop `MyPartner.Host`, unregister the `MyPartner.Desktop` sparse package, and remove staged OneDrive binaries in `%LOCALAPPDATA%\MyPartnerApp` without touching repository source files.
  - Added guarded `-InstallDir` cleanup (only deletes directories outside the repository root containing `MyPartner.Host.exe`) and `-RemoveData` support for clearing unpackaged `%LOCALAPPDATA%\MyPartner` data.
  - Updated English, Bahasa Indonesia, Japanese, and Vietnamese `README.md` documentation with 1-command uninstall usage and optional flags.
  - Expanded `AppxManifestTests.PackagingScripts_ExistAndDoNotEmbedHardcodedPfxPasswords` to verify all installer, updater, and uninstaller scripts exist.

## [1.1.6.0] - 2026-12-03
### Added
- **Direct Install/Data Folder Shortcuts & 1-Click Update in Settings and System Tray (`HostCommandDispatcher`, `BridgeSecurityGuard`, `HostSessionCoordinator`, `HostSystemActions`, `TrayIconManager`, `DataBackupSection`, `Install-MyPartner.ps1`, `README.md`):**
  - Added **Open Install Folder**, **Update MyPartner**, and **Open Data Folder** shortcut buttons directly in **Settings → Data & Backup** (translated across supported languages) plus an **Open Install Folder** item in the **System Tray** context menu so users on any laptop never have to search for where MyPartner is installed.
  - Updated `Install-MyPartner.ps1` to write `install-info.json` next to the binaries so even custom `-InstallDir` or OneDrive-staged installations automatically locate the Git repository and `update.cmd` safely.
  - Updated `README.md` across English, Bahasa Indonesia, 日本語, and Tiếng Việt to highlight in-app updating first.

## [1.1.5.0] - 2026-12-03
### Added
- **One-Command Cross-Laptop Updater (`update.cmd`, `packaging/Update-MyPartner.ps1`, `README.md`):** Added `.\update.cmd` to stop any running host, pull the latest commits from `origin/main`, rebuild the React UI + .NET 9 Release host, update the Windows Sparse Package without touching personal AppData, and relaunch MyPartner — plus step-by-step update instructions (git clone & ZIP) across English, Bahasa Indonesia, 日本語, and Tiếng Việt in `README.md`.
### Fixed
- **Full App-Wide i18n Coverage & Single-Line Expanded Tab Bar (`translations.ts`, `ExpandedCard`, `FocusTab`, `NotesTab`, `ShelfTab`, `SystemTab`, `AgendaTab`, `TransientToast`, `BehaviorSection`, `ModulesSection`, `PrivacySecuritySection`, `DataBackupSection`):**
  - Localized previously hardcoded English controls, labels, placeholders, stats, empty states, and settings options across all Dynamic Island tabs (`Focus`, `Notes`, `Shelf`, `System`, `Agenda`, `TransientToast`) and all Settings sections (`Behavior`, `Modules`, `Privacy & Security`, `Data & Backup`) for Vietnamese (`Tiếng Việt`), Indonesian, Japanese, and additional languages.
  - Widened `ExpandedCard` (`456px`) with `whitespace-nowrap` pill tabs so multi-word Vietnamese tab labels (`Trực tiếp`, `Tập trung`, `Lịch trình`, `Ghi chú`, `Kệ tệp`, `Hệ thống`) stay aligned on a single horizontal row.

## [1.1.4.0] - 2026-12-03
### Added
- **Vietnamese UI Language (`Tiếng Việt`, `vi`):** Added **Tiếng Việt** to Settings → Appearance (`translations.ts`, `types.ts`, `HostSettingsSnapshot`) and added a full **Tiếng Việt** section to `README.md` (giving MyPartner 9 UI languages total).
- **One-Command Cross-Laptop Installer (`install.cmd`, `packaging/Install-MyPartner.ps1`):** Added an automated Windows installer launcher that validates Node.js, `.NET 9 SDK`, and WebView2, builds the React UI before the .NET Host in the correct order, bypasses PowerShell `ExecutionPolicy`, automatically stages out of `OneDrive` folders when needed, registers the Sparse Package (`MyPartner.Desktop`) when Developer Mode is active (or cleanly falls back to Portable mode), and launches MyPartner.
### Changed
- **Hardened `Register-SparsePackage.ps1` & Updated `README.md` (4 Languages):** Added PowerShell 7 (`pwsh`) `Appx` compatibility import, explicit pre-flight checks for `ui-dist\island.html` and Windows Developer Mode (`0x80073CFF` prevention), AppContainer read ACLs on `ExternalLocation`, explicit `.NET 9 SDK` + `winget` instructions, and troubleshooting fixes across English, Bahasa Indonesia, 日本語, and Tiếng Việt.
### Fixed
- **Non-Latin & Multi-Script Lyrics Lookup, Parsing, and Display (`LyricsService`, `LrcParser`, `CompactView`, `island.css`):**
  - Normalized Unicode NFC + full-width Japanese/CJK punctuation/brackets (`（...）`, `【...】`, `［...］`, `\u3000`) and CJK/featured artist separators (`×`, `、`, `／`, `/`) while preserving hyphenated names like `Sơn Tùng M-TP`.
  - Added bilingual title splitting (searching both native and parenthetical Romanized/English titles), Vietnamese/Latin diacritic folding (`Đ`/`đ` + combining marks), title-only duration-guarded LRCLIB search fallback (`<= 8s` match) when Spotify artist script differs from LRCLIB, and one-time retry once late SMTC duration arrives.
  - Updated `LrcParser` to accept full-width LRC brackets/colons, strip inline `<mm:ss.xx>` karaoke timestamps, and normalize lines to Unicode Form C, and updated `TypingLyricLine` in `CompactView` to animate by `Intl.Segmenter` grapheme clusters with multi-script Windows UI font fallbacks.

## [1.1.3.0] - 2026-12-03
### Added
- **Multi-Language Support (`translations.ts`, `SettingsApp`, `AppearanceSection`, `ExpandedCard`, `LiveTab`, `AgendaTab`, `HostSettingsSnapshot`):**
  - Added a persistent **Language** selector in Settings → Appearance supporting 8 languages: **English**, **Bahasa Indonesia**, **日本語**, **한국어**, **简体中文**, **Español**, **Français**, and **Deutsch**, synchronized live across Settings and the Dynamic Island UI.
### Changed
- **Default-Hidden Expanded Lyrics (`LiveTab`):** Synced lyrics inside the expanded Dynamic Island player are now collapsed/hidden by default and revealed on demand when pressing the **Lyrics** toggle button.
- **Typing-Text Compact Pill Lyrics (`CompactView`, `IslandShell`, `island.css`):** Replaced ellipsis-truncated (`...`) compact lyrics with a progressive typing-text animation featuring wider pill bounds (`max-w-[440px]`), auto-following horizontal viewport scroll, and a subtle blinking cursor so the entire lyric line stays readable.
### Fixed
- **Opacity Persistence & Slider Controls (`HostSettingsSnapshot`, `AppearanceSection`, `IslandShell`):** Added missing `ActiveOpacityPercent` (expanded range `20%–100%`), `IdleFadeEnabled`, and `IdleOpacityPercent` (`5%–100%`) fields to `HostSettingsSnapshot` so opacity settings persist cleanly across `app:bootstrap` and app restarts, fixed the miniature preview hover state to accurately reflect `activeOpacityPercent`, and synchronized opacity across split-mode secondary bubbles.

## [1.1.2.0] - 2026-12-02
### Fixed
- **PDF & Photo Schedule Scanner — Persist State Across File Picker & Support Japanese/2D Weekly Timetables (`AgendaTab`, `islandStore`, `hostBridge`, `DocumentScheduleScannerService`, `ScheduleTextExtractor`):**
  - Prevented the Dynamic Island from auto-collapsing and unmounting `AgendaTab` while the native OS file picker (`isModalDialogOpen`) or scanned-schedule review panel (`agendaScanReview`) is active, and preserved scan busy/status/review state in `islandStore` with a 5-minute interactive dialog bridge timeout.
  - Added multi-language offline Windows `OcrEngine` fallback (trying installed language recognizers such as `ja` / `en-US` when the primary profile language yields fewer than 3 schedule items) and increased PDF rasterization width to 2400 px.
  - Added 2D weekly timetable grid parsing (`ExtractFromLayout`) using OCR word bounding boxes (weekday column headers in English, Indonesian, and Japanese `月曜日`–`日曜日` × period/time rows, excluding footer tables), NFKC full-width normalization, OCR CJK/spaced-letter cleanup (`JavaScript`, `PHP`, `09:30~11:00`), and Japanese `YYYY年M月D日` / `YYYY/MM/DD` date parsing while preserving full HTML/XSS/bidi/dangerous-URI sanitization.
### Changed
- **Repository & Solution Organization (`docs/`, `tests/`, `MyPartner.sln`, `.gitignore`, `.gitattributes`, `.editorconfig`):** Moved design specs and plans to `docs/specs/` and `docs/plans/`, aligned test folders/namespaces 1-to-1 with `src/` (`Security/ClipboardFormatFilterTests.cs`, `Services/HostCoordinatorTests.cs`, `Packaging/AppxManifestTests.cs`), nested all projects consistently in `MyPartner.sln`, added `.gitattributes` and `.editorconfig`, ignored packaging registration metadata in `.gitignore`, and documented the folder layout in `README.md`.

## [1.1.1.0] - 2026-12-02
### Fixed
- **Prevent Taskbar Preview & Auto-Hide Taskbar Blanking (`FullscreenDetector`, `Win32Interop`, `IslandWindow`):**
  - Added `DWMWA_EXCLUDED_FROM_PEEK` and `DWMWA_DISALLOW_PEEK` on `IslandWindow` (and its drop overlay) so hovering Windows 11 taskbar thumbnail previews or Aero Peek never hides/cloaks the Dynamic Island.
  - Excluded Windows 11 taskbar thumbnail/flyout shell classes (`TaskListThumbnailWnd`, `XamlExplorerHostIslandWindow`, `TopLevelWindowForOverflowXamlIsland`, `Windows.UI.Core.CoreWindow`, etc.) and shell host processes (`explorer`, `ShellExperienceHost`, `StartMenuExperienceHost`, `SearchHost`, etc.) from fullscreen detection.
  - Updated `FullscreenDetector` to use visible `DWMWA_EXTENDED_FRAME_BOUNDS` (filtering cloaked windows via `DWMWA_CLOAKED`) and ignore `WS_CAPTION | WS_MAXIMIZE` windows on auto-hide taskbar monitors (including 1–2 px auto-hide work-area strips and `QUNS_BUSY`), ensuring normal maximized apps and taskbar popups never make the Island disappear and reappear.

## [1.1.0.0] - 2026-12-02
### Added
- **Hardened 100% Offline PDF & Photo Schedule Scanner (`DocumentScanValidator`, `ScheduleTextExtractor`, `DocumentScheduleScannerService`, `AgendaTab`):**
  - Scan class timetables, calendars, and event schedules from local `.pdf`, `.png`, `.jpg`, `.jpeg`, `.webp`, or `.bmp` files entirely offline via Windows `PdfDocument` + `OcrEngine`.
  - **Multi-Layer Security Hardening:** Native OS file picker only (UI cannot pass raw paths), strict symlink/reparse-point rejection, 10 MB photo / 15 MB PDF / 5-page cap, magic-byte header validation (`%PDF-`/image signatures), `ImageSanitizer` EXIF/polyglot stripping before OCR, static bitmap PDF rendering only (zero PDF JS/Action execution), OCR text sanitization stripping `<tags>`, control chars, bidi overrides, and `javascript:`/`data:`/`file:` URIs, plus a mandatory review-with-checkboxes confirmation screen before saving into SQLite.
### Fixed
- **Laptop Brightness via Official `System.Management` (`AudioBrightnessService`):** Replaced custom WMI COM vtable interop with `System.Management` `WmiMonitorBrightness` / `WmiMonitorBrightnessMethods` / `ManagementEventWatcher` for reliable laptop backlight detection and slider control.
- **Zero-Blanking App/Tab Switching (`IslandWindow`, `FullscreenDetector`):** Removed `WS_EX_LAYERED` + `SWP_FRAMECHANGED` window style toggling from click-through state transitions (relying on physical `SetWindowRgn` clipping) and restricted `QUNS_BUSY` fullscreen detection so clicking other apps or browser tabs never briefly hides or flashes the Dynamic Island.

## [1.0.9.0] - 2026-12-02
### Fixed
- **Laptop Display Brightness Control (`AudioBrightnessService`):** Fixed native WMI COM `VARIANT` marshaling (`[MarshalAs(UnmanagedType.Struct)]`) on `IWbemClassObject.Get/Put/Next` and corrected the WMI property query from `Levels` to `Level` (with non-`Active` fallback), restoring native laptop backlight slider detection and control.
- **Zero-Flicker Media Play/Pause Transitions (`MediaSessionService`, `IslandWindow`):** Prevented SMTC transient `PlaybackStatus.Changing` states from briefly mapping to `"stopped"` (which caused the Dynamic Island to vanish/fade during Spotify Pause/Play), and deduplicated `SetWindowRgn` updates with `bRedraw: false` to eliminate redraw flicker.

## [1.0.8.0] - 2026-12-02
### Fixed
- **IPv4-First `SocketsHttpHandler` & 1 MB Buffer (`LyricsService`):** Fixed `.NET HttpClient` hanging on broken/blackholed IPv6 routes to `lrclib.net` by connecting over IPv4 (`AddressFamily.InterNetwork`) first with a 10s timeout and gzip/deflate decompression, and increased `MaxResponseContentBufferSize` from 256 KB to 1 MB for full search responses.
- **Secondary Lyrics Fallback (`lyrics.ovh`):** Added `api.lyrics.ovh` plain-lyrics fallback whenever LRCLIB returns no match for a track.

## [1.0.7.0] - 2026-12-02
### Fixed
- **Spotify Track Normalization, Fuzzy Lyrics Fallback & Offline Detection (`LyricsService`, `SyncedLyricsView`):**
  - Cleaned track titles (`(feat. ...)`, `- Remastered ...`, `(Official ...)`) and primary artist names (`Artist — Album`, multi-artist splits) before querying LRCLIB and computing cache keys.
  - Added `/api/search?q=` fuzzy fallback selecting the synced match closest to track duration.
  - Distinguished DNS/network failures (`status: "offline"`) from actual missing lyrics (`status: "notFound"`), allowing automatic retry when network recovers and showing `"Lyrics server unreachable (check internet / DNS)"` instead of a misleading `"No lyrics found"`.

## [1.0.6.0] - 2026-12-02
### Improved
- **Apple Music / Spotify-Style Synced Lyrics Experience (`SyncedLyricsView`, `LiveTab`, `IslandShell`, `island.css`):**
  - Redesigned the lyrics container into a clean, borderless glass viewport resting directly over the enriched vibrant album-art blur backdrop.
  - Added top & bottom soft alpha gradient fade (`lyrics-fade-mask`) with hidden scrollbar (still smoothly scrollable via wheel/trackpad).
  - Added left-to-right active vocal sweep illumination (`--lyric-progress` + subtle glow) and smooth scale transitions.
  - Added soft depth-of-field blur (`0.55px`–`1.1px`) on inactive lines that sharpens on hover and supports clicking any line to seek directly to that timestamp.
  - Added sequential 3-dot interlude animation for both song intros and long mid-song instrumental breaks.

## [1.0.5.0] - 2026-12-02
### Fixed
- **Start Menu & Taskbar Icon Visibility (`Register-SparsePackage.ps1` & `Assets`):** Granted read access for Windows AppContainer (`*S-1-15-2-1` / `ALL APPLICATION PACKAGES`) on `packaging\` and `Assets\` during package registration, removed un-indexed loose `targetsize-*` PNGs, and re-cropped icons edge-to-edge without outer dark padding.
- **Music-Only Lyrics Filtering (`MediaContentClassifier`, `MediaSessionService`, `LiveTab`, `CompactView`):** Synced lyrics lookup and UI are now restricted strictly to audio music playback — Netflix, Disney+, Prime Video, episode/season titles, long videos (>20m), video playback types, and non-music sessions (such as Riot Client) no longer trigger or show lyrics.
### Added
- Unit tests in `MediaContentClassifierTests.cs` and `IslandComponents.test.tsx` verifying Netflix/video exclusion from lyrics.

## [1.0.4.0] - 2026-12-02
### Fixed
- **Scroll wheel no longer hijacks system volume (`LiveTab` & `CompactView`):** Removed accidental mouse-wheel volume stepping (`stepVolumeByWheel`) from the Now Playing card, lyrics pane, and compact pill so scrolling lyrics or hovering over the Dynamic Island never unintentionally raises or lowers Windows volume.
### Added
- Regression test in `IslandComponents.test.tsx` ensuring mouse-wheel scrolling over `LiveTab` and `CompactView` never emits `audio:setVolume`.

## [1.0.3.0] - 2026-12-02
### Added
- **Spotify-Style Dynamic Album-Art Backdrop:** Blurred album artwork with dynamic dominant-accent radial gradient wash inside the Dynamic Island pill and expanded card.
- **Synced Lyrics (`.lrc`) & Offline Cache:** Added `LrcParser` in `MyPartner.Core`, `LyricsService` in `MyPartner.Host` (LRCLIB zero-credit lookup + local `.lrc` folder support + permanent offline disk/memory cache under `%LOCALAPPDATA%\MyPartner\lyrics_cache\`), real-time synced scrolling & intro dots in `LiveTab`, live lyric preview in `CompactView`, and a `Synced Lyrics` toggle under Settings → Modules.
- **Multilingual `README.md`:** Added complete setup, feature, troubleshooting, and uninstall documentation in **English (Main)**, **Bahasa Indonesia**, and **日本語**.

## [1.0.2.0] - 2026-12-02
### Fixed
- **Zero-Blocking Desktop Click-Through:** Applied physical Win32 `SetWindowRgn` (`CreateRoundRectRgn` / `CombineRgn`) clipped strictly to active pill/card hit rects so transparent regions and WebView2 child HWNDs never intercept clicks on underlying apps.
- **Spotify Playback Control & Session Priority:** Updated `MediaSessionService.PlayPauseAsync` to invoke explicit `TryPauseAsync()` / `TryPlayAsync()` (falling back to `TryTogglePlayPauseAsync()`), refresh media state immediately, and prioritize active `Playing` SMTC sessions over idle sessions.
- **Start Menu & Taskbar Icon Packaging:** Bundled PNG visual assets (`Square44x44Logo.png`, `Square150x150Logo.png`, `StoreLogo.png`, and unplated target-size icons) into the Release build output `Assets\` folder so Windows Sparse Package resolves them cleanly.
### Added
- **Overall Island Opacity Slider (`40%–100%`):** Added `Island Opacity` control alongside `Auto-Fade when Idle` in Settings → Appearance.

## [1.0.1.0] - 2026-12-02
### Fixed
- **Settings Sidebar Navigation:** Locked Settings viewport height (`h-screen overflow-hidden`) with independent content scrolling, explicit clickable sidebar layers, and per-section React error boundary recovery.
- **Layered Window Framing:** Paired `WS_EX_LAYERED` + `SWP_FRAMECHANGED` and `WM_NCHITTEST` (`HTTRANSPARENT`) on `IslandWindow`.
### Added
- **Idle Transparency (Default ON):** Added `Auto-Fade when Idle` (default enabled at `18%` opacity, smoothly fading back in on hover or active events).
- **Custom MyPartner Icon:** Created custom obsidian/aurora Dynamic Island icons (`MyPartner.ico` and Sparse Package PNG assets) wired into the executable, Settings window, System Tray, and Start Menu.

## [1.0.0.0] - 2026-12-02
### Added
- Initial complete **MyPartner Phase 1** release on `main`: offline-first Dynamic Island (`Floating Pill` & `Notch-style`), SMTC media controls, Volume & Brightness (Core Audio / WMI / DDC-CI), Pomodoro/Focus/Timers/Alarms/Checklist, Offline Calendar & `.ics` import, Quick Notes, Top-Edge File Shelf & encrypted Clipboard History, Privacy Indicators & Notification Bridge, Global Hotkeys, System Tray, and JSON Backup/Restore.
