# MyPartner Phase 2A — AI Partner, Universal Translator, Screen-Snip Vision & Document Studio

**Date:** 2026-12-04  
**Status:** Approved  
**Target Platform:** Windows 10 (version 2004 / build `19041`+) and Windows 11 (`10.0.26300.0`+, Evergreen WebView2 Runtime)  
**Prerequisite Baseline:** MyPartner Phase 1 (`v1.1.8.0` on `main`)

---

## 1. Overview, Intent, and The Why

MyPartner Phase 2 transforms the non-intrusive Dynamic Island into a desktop-native companion built specifically for **students and knowledge workers** who spend hours reading, writing, watching long explanations (often 1–3 hour lectures/videos in **Japanese and English**), and preparing reports, exam study materials, and workplace deliverables.

Phase 2 follows MyPartner's core ethos (**"Membantu, bukan mengganggu" / Helpful, Never Intrusive**) and is delivered in three sequential sub-phases so value ships cleanly without destabilizing Phase 1:

1. **Phase 2A (This Specification):** Multi-Provider AI Brain + Automatic Offline Failover + Contextual All-Language Translator + Desktop `Select-to-Translate` & `Screen-Snip Vision` + Online Web Research with Citations + Native `.pdf` / `.docx` / `.xlsx` Export + Ultra-Lightweight Transparent Glassmorphism **AI Studio** window.
2. **Phase 2B (Planned Follow-On):** Live System Audio Capture (`WASAPI Loopback`) + Floating Auto-Translated Subtitles for Zoom/YouTube/university portals + 1-click important-moment bookmarks during 1–3 hour live sessions.
3. **Phase 2C (Planned Follow-On):** Local Media & Document Studio — drag-and-drop 1–3 hour `.mp4`/`.mkv`/`.mp3` files without built-in captions, faster-than-realtime local speech transcription, and one-click structured study guides, exam practice drills, and executive reports.

Phase 2A builds the complete AI core, visual surfaces, security boundaries, and document export pipelines that Phase 2B and 2C plug directly into.

---

## 2. Goals, Non-Goals, and Anti-Goals (Phase 2A)

### Goals
- **Multi-Provider AI Architecture with Auto-Offline Failover:**
  - Support **Gemini** (default cloud engine with native web grounding & Vision), **OpenAI-Compatible** endpoints (OpenAI, OpenRouter, DeepSeek, Groq, or local LM Studio), and **Ollama Local** (`127.0.0.1:11434`) for 100% offline inference.
  - Automatically detect network loss or cloud endpoint unreachability and fail over cleanly to the configured local Ollama model, then automatically restore cloud when back online (plus manual `Cloud Only` / `Offline Only` overrides).
- **All-World-Languages Contextual Translator:**
  - Support **Auto-Detect** source language across any script (Japanese, English, Indonesian, Korean, Chinese, Vietnamese, Arabic, Thai, Russian, European languages, etc.).
  - Support translating to **any world language**, combining a searchable standard language list with quick favorites **and a free-text custom language / register target** (e.g., *Japanese Keigo (丁寧語/敬語)*, *Casual Japanese*, *Academic English*, *Formal Indonesian*).
  - Selectable tone/register presets (`Natural`, `Formal / Business & Keigo`, `Casual`, `Academic`, `Concise`).
- **Desktop-Native Superpowers (`Select-to-Translate` & `Screen-Snip Vision`):**
  - `Ctrl+Alt+T` captures highlighted text from any foreground Windows application without polluting the user's Clipboard History, opens the Island Quick Overlay in Translate mode, and translates immediately.
  - `Ctrl+Alt+S` opens a multi-monitor DPI-aware transparent snipping overlay so the user can capture unselectable text, Japanese lecture slides, math formulas, charts, or error dialogs. Online / Vision-capable local models inspect the cropped PNG directly; offline text-only local models seamlessly fall back to Phase 1's multi-language Windows `OcrEngine`.
- **Online Web Research Mode:**
  - Toggleable **Web Research** inside Chat/AI Studio that invokes Gemini's native `google_search` grounding tool, rendering clickable, verified `https://` source citation cards under answers and report drafts.
- **Native Document Export (`.pdf`, `.docx`, `.xlsx`) & MyPartner Integration:**
  - Export AI summaries, translations, reports, and structured tables cleanly to `.pdf` (full CJK/Japanese Kanji-Kana fidelity), `.docx` (Word), or `.xlsx` (Excel) via native OS save dialogs.
  - Confirmed 1-click action cards linking AI results directly into existing Phase 1 modules (**Save to Notes**, **Add to Agenda**, **Add Checklist Item**, **Start Pomodoro**) routed through `HostCommandDispatcher`.
- **Ultra-Lightweight Transparent Glassmorphism AI Studio:**
  - Smooth `60–120fps` frameless transparent window driven by Windows DWM native GPU backdrop (`Acrylic` / `Mica`) paired with transparent WebView2 and zero heavy scrolling CSS `backdrop-filter: blur()`.

### Non-Goals (Phase 2A)
- Live `WASAPI` system-audio capture and real-time streaming video subtitles (deferred to **Phase 2B**).
- Offline video/audio file demuxing and faster-than-realtime Whisper transcription of 3-hour `.mp4`/`.mkv` files (deferred to **Phase 2C**).
- Embedding `LLamaSharp` / raw multi-hundred-MB CUDA/Vulkan DLLs inside the MyPartner `.exe`.
- Cloud user accounts, server-side history sync, or silent/unconfirmed edits or deletions of user Notes, Agenda, or Files.
- Suppressing other apps' windows or stealing focus during passive updates.

### Anti-Goals (Failure Conditions)
- Using scrolling CSS `backdrop-filter: blur()` layers that cause visible frame drops or high GPU/CPU usage during long conversations or scrolling.
- Exposing raw API keys to the WebView2 JS layer, leaking keys in diagnostic logs, or writing keys into `app:exportBackup` JSON backups.
- Allowing WebView2 to open direct network connections (`connect-src` MUST remain `'none'`).
- Producing `.pdf`, `.docx`, or `.xlsx` files with broken Japanese Kanji/Kana glyphs (tofu boxes) or letting AI-generated HTML/script tags execute during PDF rendering.
- Sending Clipboard History, Scratchpad Notes, Agenda items, or third-party notifications to cloud providers without explicit user initiation.

---

## 3. Verified Target Hardware & Approaches Considered

### Verified Baseline Hardware (Target Reference Machine)
- **CPU / RAM:** `AMD Ryzen 7 5800H`, `15.4–16 GB RAM`
- **GPU:** `NVIDIA GeForce RTX 3060 Laptop GPU` (alongside integrated Radeon Graphics)
- **Storage / Tooling:** `.NET 9 SDK`, `Node.js`, Windows 10/11; `Ollama` optional companion (`winget install Ollama.Ollama`) enabling fast local inference for `4B–8B` multilingual/Vision models such as `gemma3:4b` (recommended default local Vision + multilingual model) or `qwen2.5:7b` (text-focused Japanese/English/Indonesian).

### Approaches Considered
1. **Approach 1 — Hybrid Multi-Surface UI (Island Quick Overlay + Dedicated Glassmorphism `AI Studio` Window) + Multi-Provider C# Host (`Gemini` / `OpenAI-Compatible` / `Ollama` Auto-Offline) [SELECTED]**
   - **How it works:** Fast actions (`Translate`, `Snip`, quick question) appear smoothly inside a subtle secondary overlay on the Dynamic Island (`ExpandedCard` bottom-right micro-trigger beside the Hidden Calculator + global hotkeys `Ctrl+Alt+A`, `Ctrl+Alt+T`, `Ctrl+Alt+S`). Deeper workflows (multi-turn study Q&A, online research citations, report drafting, table preview, `.pdf`/`.docx`/`.xlsx` export, and future 2B/2C transcripts) run inside a standalone glassmorphism **`AiStudioWindow`** that users can snap split-screen beside lectures or PDFs.
   - **Trade-offs:** Adds a dedicated WebView2 window entrypoint (`studio.html`, initialized on-demand when first opened and optionally hidden/closed to free RAM when unused) and assumes optional external `Ollama` installation for offline LLM inference (with built-in status detection and `winget` setup guidance).
2. **Approach 2 — Everything Inside the `456×345px` Dynamic Island Card**
   - **How it works:** Same C# multi-provider backend, but renders Chat, Citations, Translator, and Export strictly inside `ExpandedCard`.
   - **Trade-offs:** Keeps surface count minimal, but `456×345px` severely cramps split-screen reading alongside a lecture video, makes web citation cards and spreadsheet previews awkward, and cannot comfortably host 3-hour session transcripts in Phase 2B/2C.
3. **Approach 3 — Bundled In-Process Local LLM (`LLamaSharp` CUDA/AVX Binaries Inside Host)**
   - **How it works:** Replaces external `Ollama` with embedded native C++/CUDA inference bindings shipped inside MyPartner.
   - **Trade-offs:** Eliminates installing Ollama, but bloats MyPartner's installer/repo artifacts by hundreds of megabytes, complicates Windows Sparse Package asset registration, and is fragile across diverse user GPUs (RTX vs AMD iGPU vs CPU-only laptops).

### Why Approach 1 Was Selected
Approach 1 keeps the Dynamic Island lightning-fast for 2-second translations and screen snips while giving students and workers an ergonomic, zero-lag glass workspace that scales naturally into live subtitles (2B) and 3-hour media transcription (2C) without bloating MyPartner's core distribution.

---

## 4. UI/UX Architecture & Zero-Lag Glassmorphism Design

### 4.1 Surface 1 — Dynamic Island Quick AI / Translator Overlay
Following the exact uncluttered pattern introduced by the Hidden Calculator in `v1.1.8.0`:
- **Trigger Placement:** Top 6 tabs (`Live`, `Focus`, `Agenda`, `Notes`, `Shelf`, `System`) remain untouched. A second subtle bottom-right micro-button (`Sparkles`/`Languages`, `opacity-25 hover:opacity-100`) sits neatly beside the Calculator micro-trigger inside `ExpandedCard`. Global hotkey **`Ctrl+Alt+A`** specifically toggles `AiQuickOverlay` on the Island (summoning over fullscreen if enabled), consistent with `Ctrl+Alt+C` (Calculator), while `↗ Open in Studio` or Settings/Tray launches `AiStudioWindow`.
- **Ephemeral Until Promoted:** Interactions inside `AiQuickOverlay` (including high-frequency `Ctrl+Alt+T` highlights and `Ctrl+Alt+S` snips) stay ephemeral in RAM during the session so daily lookups do not clutter `ai_sessions`. Clicking **`↗ Open in Studio`** promotes the active prompt/response (or translation/snip) into a persisted `ai_sessions` entry inside `AiStudioWindow`.
- **Mutual Exclusion:** Opening `AiQuickOverlay` closes `CalculatorPanel` (and vice versa), pauses Island auto-collapse, and captures keyboard focus cleanly (`island:requestFocus`); `Escape` closes the overlay back to the active tab before a second `Escape` collapses the Island.
- **3 Compact Modes inside Overlay:**
  1. **`AI`:** Single-turn quick question / explanation box + compact streaming response + 1-click `Save to Notes` & `↗ Open in Studio` (seamlessly transfers the conversation into `AiStudioWindow` as a persistent session).
  2. **`Translate`:** `Auto-Detect ▾` ⇄ Target language picker (searchable world languages + free-text custom target/register) + tone selector (`Natural`, `Formal / Keigo`, `Casual`, `Academic`, `Concise`) + Copy & Save buttons.
  3. **`Snip`:** Launches `Ctrl+Alt+S` snip capture, displays thumbnail preview + `Translate` / `Explain` / `Extract Text` quick prompt chips, and streams result.
- **Live Status Pill:** Displays current engine & state at a glance (e.g., `● Gemini · Online`, `● OpenAI · Online`, or `● Ollama · Offline`).

### 4.2 Surface 2 — Dedicated `AiStudioWindow` (`studio.html`)
A standalone frameless WPF + WebView2 window modeled structurally after `SettingsWindow` + `WebViewBridgeHost`, configured with `transparentBackground: true`.

#### Native GPU Glassmorphism Architecture (60–120fps, Zero Scroll Lag)
1. **OS-Level Backdrop Composition (`WindowChrome` + DWM Win32):**
   - `AllowsTransparency` is **avoided** on the WPF `Window` in favor of native `WindowChrome` (`GlassFrameThickness = -1` / `DwmExtendFrameIntoClientArea` + `DwmSetWindowAttribute`) so hardware acceleration, native Snap Layouts, smooth resize, and WebView2 composition render without WPF software-rasterization penalties.
   - **Windows 11 (`build 22621+`):** Calls `DwmSetWindowAttribute` with `DWMWA_SYSTEMBACKDROP_TYPE` (`38`):
     - `Acrylic` (`DWMSBT_TRANSIENTWINDOW = 3`) — crisp translucent blur revealing lecture slides/videos underneath *(Default)*.
     - `Mica` (`DWMSBT_MAINWINDOW = 2`) — calm wallpaper-tinted glass for distraction-free reading.
     - Plus `DWMWA_USE_IMMERSIVE_DARK_MODE = 1` (`20`) and `DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND` (`33`).
   - **Windows 10 (`build 19041–22000`):** Gracefully falls back to `SetWindowCompositionAttribute` (`ACCENT_ENABLE_ACRYLICBLURBEHIND` when enabled, or clean translucent dark obsidian tint if unsupported) so it never crashes or looks broken on Windows 10.
2. **Strict Frontend Lightness Rules:**
   - **Prohibit `backdrop-filter: blur(...)` inside scrollable panels, message bubbles, or lists.** Inner surfaces rely purely on subtle translucent dark tints (`rgba(15, 18, 26, var(--studio-panel-alpha))`, default `0.56`) + `1px solid rgba(255, 255, 255, 0.10)` borders.
   - **High-Contrast Multilingual Typography:** Primary text uses `#F4F4F5` with Windows CJK-first sans/monospace stack (`"Segoe UI Variable Text", "Yu Gothic UI", "Meiryo", "Malgun Gothic", "Microsoft YaHei", system-ui`) so dense Kanji, Furigana-like annotations, formulas, and tables stay crisp over bright or busy video backgrounds.
   - **Frameless Glass Title Bar Controls:**
     - Draggable top chrome bar (no thick OS title bar)
     - Provider/Network status badge (`Gemini · Online` / `Ollama · Offline`) + quick routing selector (`Auto` / `Cloud` / `Offline`)
     - **Glass Opacity Slider (`55%–100%`)** adjusting background alpha tint dynamically
     - **`Acrylic` / `Mica` Backdrop Switch**
     - **Pin Always-on-Top (`Topmost`) toggle** so students/workers can float AI Studio transparently beside full/half-screen videos or editors
     - Minimize / Maximize-Restore / Close buttons (`Close` hides or disposes cleanly according to user session state; window size/position persists in SQLite `settings`)
3. **Workspace Navigation inside AI Studio:**
   - **Active Phase 2A Views:**
     - `Chat & Research`: Session history sidebar (new, pin, rename, delete), streaming assistant replies (safe AST Markdown + syntax-highlighted code + math/code copy), **Web Search toggle**, **Screen-Snip attach button**, and confirmed **MyPartner Action Cards** (`Save to Notes`, `Add to Agenda`, `Add Checklist Item`, `Start Pomodoro`).
     - `Translator Studio`: Side-by-side source/target panes with live word/character counter, bilingual dictionary/nuance breakdown toggle (especially helpful for Japanese vocabulary/grammar explanations), `Auto-Detect` source, unlimited target language + custom register field, tone presets, and quick export.
     - `Document Studio`: Works both as a **staging/preview editor** (`Send to Document Studio` from `Chat & Research` or `Translator Studio`) **and** as a structured generator (`ai_sessions.mode = 'document'`) with 1-click AI formatting presets (*Executive Summary*, *Exam Study Guide*, *Structured Excel Table* emitting multi-sheet JSON) before exporting cleanly to **`.pdf`**, **`.docx`**, or **`.xlsx`**.
   - **Reserved Phase 2B / 2C Navigation Hooks:** Disabled/upcoming subtle slots or clean modular view registry (`Live Transcript` for 2B, `Media & File Studio` for 2C) so future UI tabs drop straight into the same shell without redesigning `AiStudioWindow`.

---

## 5. Multi-Provider AI Engine & Auto-Offline Failover (C# Host)

All AI networking, prompt assembly, streaming parsing, SSRF validation, and credential storage live strictly in **`MyPartner.Host` / `MyPartner.Core`**. The UI never holds API keys and never performs HTTP requests.

### 5.1 Unified Provider Contract (`IAiProvider`)
Each provider implements a unified internal interface supporting:
- **Capability metadata:** `ProviderId` (`"gemini" | "openaiCompat" | "ollama"`), `SupportsStreaming`, `SupportsVision`, `SupportsWebSearch`, `RequiresNetwork`.
- **Streaming completion:** `IAsyncEnumerable<AiStreamChunk>` emitting delta text chunks, optional grounding citations (`Title`, `Url`), optional proposed MyPartner action proposals, and final token/status completion.
- **Health/Connectivity probe:** Lightweight test endpoint used by Settings *"Test Connection"* and auto-recovery probing.

#### Supported Providers in Phase 2A
1. **Google Gemini (`gemini`) — Default Cloud Provider**
   - Uses official Gemini REST API (`generativelanguage.googleapis.com`, strictly `https://`) with `x-goog-api-key` header (never query-string API key in URLs so logs never leak keys).
   - Default text/vision model: `gemini-2.5-flash` (user-editable string in Settings, e.g., `gemini-2.5-pro`).
   - **Web Research Mode:** Attaches `"tools": [{ "google_search": {} }]` to requests when Web Research is ON; parses `candidates[0].groundingMetadata.groundingChunks` into verified `https://` citations (`AiCitation { Title, Url }`).
   - **Vision:** Sends sanitized PNG image (`inlineData` base64) alongside user prompt for Screen-Snip Vision.
2. **OpenAI-Compatible (`openaiCompat`) — Flexible Subscription Provider**
   - Supports OpenAI, OpenRouter, DeepSeek, Groq, Azure/OpenAI-compatible gateways, or local LM Studio via `/v1/chat/completions` (`stream: true` SSE).
   - User configures `BaseUrl` (default `https://api.openai.com/v1`), optional `ApiKey`, `Model` (e.g., `gpt-4o-mini`, `deepseek-chat`, etc.), and `SupportsVision` toggle.
   - **SSRF Validation on `BaseUrl`:** C# Host parses `Uri` and permits ONLY `https://` public hosts (blocking loopback ambiguity and private/link-local/cloud-metadata IPs such as `127.x` unless explicit `http://127.0.0.1` / `http://localhost` for local LM Studio, blocking `169.254.0.0/16`, `10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16` unless user explicitly opts into localhost). No HTTP redirects followed automatically to unvalidated destinations.
3. **Ollama Local (`ollama`) — 100% Offline Provider**
   - Hard-pinned strictly to `http://127.0.0.1:{port}` (default `11434`, port clamped `1024–65535`, non-loopback hosts rejected).
   - Discovers installed models live via `GET /api/tags` and streams responses via `POST /api/chat` (`stream: true`).
   - Recommended offline defaults shown in Settings:
     - **Multimodal Vision + Multilingual:** `gemma3:4b` (fast on RTX 3060, handles Japanese/English/Indonesian + Screen-Snip images directly offline).
     - **Text Multilingual:** `qwen2.5:7b` (paired with automatic Windows OCR fallback during Screen-Snip).
   - **Zero-Friction Setup UX:** Settings displays live Ollama detection (`Running · X models detected` vs `Not detected`) with a 1-click copy/run `winget install Ollama.Ollama` / `ollama pull gemma3:4b` helper card.

### 5.2 Auto-Offline Failover Router (`AiProviderRouter`)
- **Routing Mode Setting (`aiRoutingMode`):**
  - `auto` *(Default)*: Prefer configured active cloud provider (`gemini` or `openaiCompat`); fail over automatically to `ollama` when offline or unreachable.
  - `cloudOnly`: Always use configured cloud provider; show clear network error if offline.
  - `offlineOnly`: Force all AI requests locally to `ollama` regardless of internet state (maximum air-gapped privacy).
- **Offline Detection & Recovery Triggers:**
  1. Passive signal via `NetworkChange.NetworkAvailabilityChanged` + `NetworkInterface.GetIsNetworkAvailable()`.
  2. Active fast-fail detection on cloud requests (DNS/socket `HttpRequestException`, `TaskCanceledException` on connect timeout `<= 4s` before first stream token arrives — if stream hasn't started yet and `aiRoutingMode == "auto"`, transparently retry the exact prompt on `ollama` and tag the message badge `Auto-Offline · Ollama`).
  3. **Live Status Broadcast:** `ai:status` push event updates Dynamic Island and AI Studio badges within 1 second (`online` / `offlineFallback` / `offlineUnavailable`).
  4. **Web Research Fallback When Offline or Non-Gemini:** When the user enables the **Web Research** toggle while `Auto-Offline` fails over to `ollama` or when an `openaiCompat` provider without native Google Search Grounding is active (`SupportsWebSearch == false`), MyPartner does **not** abort the answer — it falls back cleanly to answering with the active/local model while displaying a clear warning banner on the response (*"Answered offline / without live web search — sources not verified"*).
  5. **Double-Unavailable Graceful Handling:** If offline **and** Ollama is not running/installed, Screen-Snip Vision automatically falls back to local **Windows `OcrEngine`** extraction so the user still gets copied/readable Japanese/English text cleanly instead of an empty failure, accompanied by a subtle prompt to start/install Ollama for offline AI reasoning.

---

## 6. Desktop-Native Workflows: Select-to-Translate & Screen-Snip Vision

### 6.1 `Select-to-Translate` (`Ctrl+Alt+T`)
1. Global hotkey `Ctrl+Alt+T` fires inside `App.xaml.cs` while the foreground app remains active.
2. Host waits briefly (`~60ms`) or ensures modifier keys don't collide, temporarily records current clipboard state safely in RAM (`ClipboardBackup`), registers an internal self-ignore suppression window inside `ClipboardWatcherService` (so the copied selection is **never recorded into Clipboard History**), synthesizes `Ctrl+C` (`SendInput`), reads the copied Unicode text (`max 8,000 chars`), and immediately restores `ClipboardBackup`.
3. If non-empty text was captured, Host opens/summons the Island Quick Overlay on `Translate` (`ai:command` `{ command: "openTranslateWithText", text }`) and begins streaming translation into the user's configured default target language.
4. If no text was selected (e.g., cursor was in a non-selectable control or image), Host opens the Quick Overlay in `Translate` mode with a quick prompt or hint to use `Ctrl+Alt+S` (Screen-Snip).

### 6.2 `Screen-Snip Vision` (`Ctrl+Alt+S`)
1. Global hotkey `Ctrl+Alt+S` (or the Snip button in Quick Overlay / AI Studio) activates `ScreenSnipOverlayWindow`:
   - Covers the entire Windows virtual desktop (`SystemParameters.VirtualScreenLeft/Top/Width/Height`) as a dark translucent overlay (`rgba(0,0,0,0.35)`) with a crisp crosshair drag rectangle and dimension readout (`W × H px`).
   - Pressing `Esc` or right-clicking cancels immediately and cleans up without modifying Island state.
2. On mouse release (`width >= 12px && height >= 12px`):
   - Captures the exact selected screen rectangle at native physical pixels via GDI `CopyFromScreen` (taking care to hide/exclude `ScreenSnipOverlayWindow` and `IslandWindow` first so the capture shows pure underlying content).
   - Passes the captured bitmap through **`ImageSanitizer`** (bounded dimensions e.g. max `2048px` longest side to keep Vision token cost & latency fast, strict clean PNG bytes in RAM — never written to disk unless the user explicitly exports/saves).
   - Stores the pending `Clipboard/Snip` RAM payload (`snipId` token, expiring automatically after use or 5 minutes) and sends a preview thumbnail `data:image/png;base64,...` to the active caller (`QuickOverlay` or `AiStudioWindow`).
3. **Analysis Path:**
   - **Vision Path (Gemini, Vision-enabled OpenAI-Compat, or Vision-capable Ollama like `gemma3:4b`):** Sends sanitized PNG directly with the selected instruction (`Translate all text naturally`, `Explain slide/problem step-by-step`, or custom prompt).
   - **Offline Text-Only Fallback (when Ollama model lacks Vision or Ollama isn't running):** Runs `OcrEngine` (trying Japanese, English, Indonesian installed packs via Phase 1's OCR pipeline) and feeds extracted text to Ollama (or displays OCR text directly if Ollama is absent).

---

## 7. Native Document Export Engine (`.pdf`, `.docx`, `.xlsx`)

Exports live in a dedicated **`DocumentExportService`** in `MyPartner.Host`, accessible from `AiStudioWindow` (and future Phase 2B/2C transcript/summary studios). Export destination paths come strictly from native `Microsoft.Win32.SaveFileDialog` in C# — the WebView2 UI never passes raw filesystem paths.

### 7.1 Export Formats
1. **`.pdf` — Chromium Print-to-PDF via WebView2 (`CoreWebView2.PrintToPdfAsync`)**
   - C# transforms structured document markdown/sections (via safe C# Markdown/AST converter with 100% HTML entity encoding and `<script>` / `javascript:` stripping — zero raw AI HTML passes through) into clean A4 print-ready HTML with embedded stylesheet and CJK-complete system fonts (`"Yu Gothic UI", "Meiryo", "Segoe UI", "Malgun Gothic", "Microsoft YaHei", sans-serif`).
   - Uses an offscreen/dedicated locked-down `CoreWebView2` instance (`AreHostObjectsAllowed = false`, `IsScriptEnabled = false`, virtual/string navigation only) to call `PrintToPdfAsync(outputPath, printSettings)` with clean margins, headers/footers, crisp tables, code blocks, and clickable HTTPS citation links.
   - **Why WebView2 PrintToPdf:** Native Windows CJK font shaping (Kanji/Kana, furigana ruby/parentheticals, mixed RTL/LTR, math, tables) works out of the box with zero third-party PDF font-licensing headaches or broken glyphs.
2. **`.docx` — Native Word OpenXML (`DocumentFormat.OpenXml`)**
   - Converts structured document AST (Title, Metadata/Date, Headings H1–H3, Paragraphs with bold/italic/inline-code spans, Bulleted/Numbered Lists, Tables with header shading & borders, Blockquotes, and Citations section) directly into valid `.docx` packages.
   - Applies explicit EastAsian + Ascii font definitions (`Yu Gothic UI` / `Calibri`) on text runs so Japanese/Indonesian/English documents open identically in Microsoft Word, LibreOffice, and Google Docs without fallback distortion.
3. **`.xlsx` — Native Excel OpenXML (`ClosedXML` or `DocumentFormat.OpenXml`)**
   - Designed for vocabulary lists (`Kanji | Reading | Meaning | Example`), weekly schedules, task/action-item trackers, comparison matrices, and numeric tables.
   - Accepts either an AI-generated structured JSON table payload (multi-sheet capable, e.g., Sheet 1: `Summary`, Sheet 2: `Key Items / Vocabulary`) or parsed Markdown tables extracted from any AI response.
   - Writes styled header rows (bold + subtle tint + frozen top row), auto-adjusted column widths (`max` capped cleanly), wrapped text cells, and strict formula-injection neutralization (any cell starting with `=`, `+`, `-`, `@`, `\t`, `\r` is written strictly as a literal string / apostrophe-safe text cell — never evaluated as an Excel formula!).

---

## 8. MyPartner Tool Integration, Data Persistence & IPC Bridge

### 8.1 SQLite Schema Extension (`MyPartnerDatabase` — Schema Migration `v2`)
Existing Phase 1 tables (`v1`) remain untouched. Migration `v2` adds three tables inside `mypartner.db` via `PRAGMA user_version` / migration version tracking:
- `ai_sessions`
  - `id TEXT PRIMARY KEY` (UUID)
  - `title TEXT NOT NULL`
  - `mode TEXT NOT NULL` (`'chat' | 'translate' | 'document'`)
  - `provider_id TEXT NOT NULL`
  - `model_name TEXT NOT NULL`
  - `pinned INTEGER NOT NULL DEFAULT 0`
  - `created_at TEXT NOT NULL`
  - `updated_at TEXT NOT NULL`
- `ai_messages`
  - `id TEXT PRIMARY KEY`
  - `session_id TEXT NOT NULL REFERENCES ai_sessions(id) ON DELETE CASCADE`
  - `role TEXT NOT NULL` (`'user' | 'assistant' | 'system'`)
  - `content_enc BLOB NOT NULL` *(Encrypted at rest via `DpapiProtector.ProtectText`)*
  - `citations_json TEXT` *(Validated `{ title, url }[]`)*
  - `actions_json TEXT` *(Proposed `HostCommandDispatcher` action cards)*
  - `metadata_json TEXT` *(Non-secret flags: `providerId`, `modelName`, `usedWebSearch`, `usedOfflineFallback`, `hasImageSnip`)*
  - `created_at TEXT NOT NULL`
- `ai_provider_secrets`
  - `provider_id TEXT PRIMARY KEY` (`'gemini' | 'openaiCompat'`)
  - `encrypted_key BLOB NOT NULL` *(Encrypted via `DpapiProtector`, CurrentUser scope)*
  - `key_hint TEXT NOT NULL` *(Masked display hint, e.g., `"••••a9f2"`, never full secret)*
  - `updated_at TEXT NOT NULL`

**Backup Isolation Rule:** `BackupService` keeps its Phase 1 `CurrentBackupVersion = 1` contract (`settings`, `notes`, `checklist`, `events`, etc.) — excluding raw `ai_sessions`/`ai_messages` history (mirroring how transient `clipboard_history` is excluded, while anything explicitly saved via **Save to Notes** or **Add to Agenda** is included in backups) and strictly **excluding** `ai_provider_secrets` so API keys can never accidentally leave the machine inside a shared backup JSON.

### 8.2 Confirmed MyPartner Actions (`HostCommandDispatcher` Reuse)
When the user asks AI to organize notes, extract exam deadlines, or start a study block, AI returns optional structured `AiProposedAction` items rendered as clear **1-click confirmation buttons** under the message:
- **Save to Notes** → `data:crud` (`entity: "notes"`, `action: "create"`)
- **Add to Agenda** → `data:crud` (`entity: "calendar"`, `action: "create"`)
- **Add Checklist Task** → `data:crud` (`entity: "checklist"`, `action: "create"`)
- **Start Pomodoro Focus** → invokes Pomodoro transition with linked task title

Nothing mutates user data automatically without the user clicking the confirmation button.

### 8.3 IPC Bridge Extension & Privilege Matrix
`BridgeSecurityGuard` and `HostSessionCoordinator` enforce strict origin-to-command privileges across three window origins (`HostOriginWindow.Island`, `HostOriginWindow.Settings`, `HostOriginWindow.AiStudio`):

| Command | Allowed Windows | Purpose |
|---|---|---|
| `app:openAiStudio` | `Island`, `Settings` | Open/focus `AiStudioWindow` (optionally passing initial view, text, or session handoff) |
| `ai:sendPrompt` | `Island`, `AiStudio` | Run streaming AI chat, Web Research, Document structuring, or Screen-Snip analysis (`requestId`, optional `sessionId` — omitted for ephemeral Island overlay) |
| `ai:translate` | `Island`, `AiStudio` | Translate text / image across any world language + tone preset (ephemeral on `Island`, optionally persisted on `AiStudio`) |
| `ai:promoteToStudio` | `Island` | Promote the active ephemeral Quick Overlay exchange into a persisted `ai_sessions` record and open/focus `AiStudioWindow` |
| `ai:cancelRequest` | `Island`, `AiStudio` | Abort active streaming AI generation cleanly (`CancellationToken`) |
| `ai:captureSnip` | `Island`, `AiStudio` | Trigger `ScreenSnipOverlayWindow` capture and return safe RAM `snipId` + preview thumbnail |
| `ai:listSessions` / `ai:getSession` / `ai:deleteSession` / `ai:renameSession` | `AiStudio` | Manage persisted AI sessions (`ai_sessions` + DPAPI-decrypted `ai_messages`) |
| `ai:exportDocument` | `AiStudio` | Native SaveFileDialog + `.pdf` / `.docx` / `.xlsx` generation via `DocumentExportService` |
| `ai:getProviderStatus` | `Island`, `Settings`, `AiStudio` | Returns non-secret provider readiness (`hasKey`, `keyHint`, active provider, Ollama running/models, network state) |
| `ai:listOllamaModels` | `Settings`, `AiStudio` | Queries local `127.0.0.1` Ollama `/api/tags` |
| `ai:saveProviderSecret` / `ai:deleteProviderSecret` | **`Settings` ONLY** | Encrypt & store or delete API keys in `ai_provider_secrets` |
| `ai:testProviderConnection` | **`Settings` ONLY** | Verifies provider key / endpoint / Ollama model health |

**New Host → UI Push Events:**
- `ai:streamDelta` (`{ requestId, deltaText, done, citations?, proposedActions?, usedProvider, usedModel, isOfflineFallback, errorCode?, errorMessage? }`)
- `ai:status` (`{ networkOnline, activeProvider, activeModel, routingMode, ollamaRunning, ollamaModels[] }`)

---

## 9. Security, Privacy & Hardening Architecture

1. **Zero Secret Exposure Across IPC & Logs:** API keys remain exclusively inside C# memory & DPAPI-encrypted `ai_provider_secrets`. `SettingsWindow` receives only `hasApiKey: bool` and `keyHint` (`••••1234`), and C# HTTP clients redact authorization headers / `x-goog-api-key` before any diagnostic error formatting.
2. **Strict WebView2 Lockdown Preserved:** `AiStudioWindow` enforces identical WebView2 security rules as `IslandWindow` and `SettingsWindow`: `connect-src 'none'`, `AreHostObjectsAllowed = false`, exact `e.Source` origin check (`https://app.mypartner.local/` in Release), external navigation blocked (external citation links open strictly via validated `app:openExternalLink` allowing `https://` / `http://` only), and zero `dangerouslySetInnerHTML` / `innerHTML` / `eval`.
3. **SSRF & Localhost Pinning:** `OllamaLocalProvider` accepts only `127.0.0.1` / `localhost`. `OpenAiCompatibleProvider` validates scheme (`https://` for remote, `http://` restricted strictly to loopback for LM Studio) and blocks RFC-1918 private networks and link-local cloud metadata IPs (`169.254.169.254`).
4. **PDF / Export Injection Defenses:**
   - `.pdf` generation disables script execution on the rendering WebView2 surface (`IsScriptEnabled = false`) and passes only C#-escaped HTML built from structured text/markdown AST.
   - `.xlsx` generation escapes leading spreadsheet formula characters (`=`, `+`, `-`, `@`, `\t`, `\r`) to neutralize CSV/Excel formula injection (DDE/CWE-1236) if external translated/web content starts with `=`.
5. **Clipboard, `PrivacyMode`, & Context Privacy:**
   - **Screen-Sharing Masking vs. AI Routing Separation:** Enabling Phase 1's **`PrivacyMode` (`Ctrl+Alt+P`)** masks sensitive UI previews across `AiQuickOverlay` and `AiStudioWindow` session sidebars/headers during screen sharing, while **AI routing (`Auto` / `Cloud Only` / `Offline Only`) stays governed strictly by `aiRoutingMode`** so users can still use cloud Gemini translations/research during a screen share if desired (switching to `offlineOnly` enforces local-only Ollama inference).
   - `Select-to-Translate` protects the user's clipboard and prevents `ClipboardWatcherService` from storing temporary selection copies.
   - MyPartner never uploads Clipboard History, Notes, Agenda, or Windows Notifications to any cloud AI provider automatically; only user-entered prompts, user-triggered selections, and user-snipped areas are transmitted.
   - Screen-Snip bitmaps remain strictly in RAM and expire automatically (`max 10 MB`, `2048px` bounding cap via `ImageSanitizer`).
6. **Least Privilege Manifest Unchanged:** `AppxManifest.xml` does NOT require adding `broadFileSystemAccess` or unsafe capabilities because `HttpClient` calls run inside the Win32 `MyPartner.Host` process and file exports use user-approved `SaveFileDialog` handles (`Package` `internetClient` check verified during Phase 2A testing — Note: verify whether desktop-bridge Win32 HTTP inside a Sparse Package succeeds cleanly without or with `internetClient`; documented as an explicit implementation verification checkpoint!).

---

## 10. Design Calls Made on User's Behalf

To keep Phase 2A actionable, lightweight, and immediately useful without extra back-and-forth, the following engineering calls were made on the user's behalf:

1. **Global Hotkeys (`Ctrl+Alt+A`, `Ctrl+Alt+T`, `Ctrl+Alt+S`):** Added non-conflicting default hotkeys alongside Phase 1's shortcuts (customizable in **Settings → Behavior & Monitors**): `Ctrl+Alt+A` (toggles `AiQuickOverlay` on the Island, with 1-click `↗ Open in Studio` for `AiStudioWindow`), `Ctrl+Alt+T` (Select-to-Translate), `Ctrl+Alt+S` (Screen-Snip Vision).
2. **Ephemeral Quick Overlay Until Promoted:** Quick AI / Translate / Snip runs in RAM without cluttering `ai_sessions` on every highlight, saving to SQLite automatically when promoted via `↗ Open in Studio` (`ai:promoteToStudio`).
3. **Unobtrusive Island Trigger Beside Calculator:** Placed the AI/Translator quick icon in `ExpandedCard`'s bottom-right micro-corner right beside the Hidden Calculator trigger (`opacity-25 hover:opacity-100`) so the 6-tab bar never wraps or crowds.
4. **Dual-Role Document Studio:** Combines staging/editing from Chat & Translator with 1-click structured AI formatting (`.pdf` / `.docx` / multi-sheet `.xlsx` JSON generation) under `ai_sessions.mode = 'document'`.
5. **Smart Local Model Recommendations (`gemma3:4b` / `qwen2.5:7b`):** Selected `Ollama` over embedded C++/CUDA libraries for cross-laptop portability, and selected `gemma3:4b` as the default recommended offline Vision+multilingual model tailored to the user's RTX 3060 (with automatic Windows OCR fallback if the user runs a text-only Ollama model).
6. **Backup Isolation (`BackupService` v1 Unchanged + Secrets Excluded):** Keeps `BackupService` v1 clean by excluding raw `ai_sessions` history (similar to `clipboard_history`, while saved Notes/Agenda/Checklist are always backed up) and strictly excluding `ai_provider_secrets`.
7. **WebView2 `PrintToPdfAsync` + Native OpenXML for Exports:** Chose Chromium's built-in `PrintToPdfAsync` (with script disabled) for `.pdf` exports so Japanese Kanji/Kana, multilingual accents, and tables render accurately with zero missing glyphs, paired with pure OpenXML libraries for native `.docx` and `.xlsx`.
8. **Frameless DWM Acrylic/Mica Glassmorphism:** Used Windows 11 native DWM backdrop attributes (`Acrylic` default, switchable to `Mica` + opacity slider + `Topmost` pin) and cheap CSS translucent panels without nested `backdrop-filter: blur()` so 60–120fps scrolling stays silky-smooth.
9. **Confirmation Cards for MyPartner Tool Actions:** AI proposes actions (save Note, create Agenda event, add Checklist task, start Pomodoro) that execute via `HostCommandDispatcher` only upon user 1-click confirmation.

---

## 11. What's Left to the Builder

When moving to implementation planning (`superpowers:writing-plans`) after user approval, the builder determines:
- Exact NuGet package selections for OpenXML `.docx` and `.xlsx` export (e.g., `DocumentFormat.OpenXml` + `ClosedXML`), verifying zero vulnerable packages and `TreatWarningsAsErrors=true` compatibility.
- Verification test confirming whether Sparse-Packaged `MyPartner.Host` requires `internetClient` in `AppxManifest.xml` (or works without it — remember Phase 1 `LyricsService` ALREADY successfully calls `https://lrclib.net` and `https://api.lyrics.ovh` without `internetClient`!).
- Exact database migration helper cleanly upgrading existing Phase 1 `LocalState\mypartner.db` files (`v1` → `v2`) idempotently without data loss.
- Exact Win32 `SetWindowCompositionAttribute` fallback for Windows 10 acrylic glass and multi-DPI coordinate mapping in `ScreenSnipOverlayWindow`.
- Streaming delta batching cadence (~30–50ms UI buffer) so rapid token streams render smoothly in React without excessive re-renders.
- Step-by-step TDD milestones, UI tests, C# unit/security tests (SSRF guard, formula injection neutralization, DPAPI secret isolation, failover router), and Phase 2B/2C interface contracts.
