# MyPartner

A lightweight, non-intrusive, Apple-inspired **Dynamic Island & Personal Productivity Partner** for **Windows 10 (version 2004 / Build 19041+) and Windows 11**.

Built with **.NET 9 (WPF + Win32 + WebView2)** and **React + TypeScript + Tailwind CSS**, using local SQLite persistence and Windows DPAPI encryption.

> **Language / Bahasa / 言語 / Ngôn ngữ:** [English (Main)](#english) · [Bahasa Indonesia](#bahasa-indonesia) · [日本語](#日本語) · [Tiếng Việt](#tiếng-việt)

---

<a id="english"></a>

## 🇬🇧 English (Main)

### Overview

**MyPartner** brings a floating pill or distinct notch-style Dynamic Island to the top of your Windows desktop without stealing focus or blocking mouse clicks behind transparent regions (`SetWindowRgn` + `WS_EX_LAYERED` precision hit-testing), paired with **MP Workspace** for Weather, Notebooks, Agenda, Keyless Translation, Document Export, and Live Auto-Transcript / OBS Subtitle Studio.

### Key Features

- **Adaptive Dynamic Island (`Floating Pill` & `Notch-style`), Beat Aura & 9 Languages**
  - Smooth spring animations (`Snappy`, `Balanced`, `Soft`) with customizable scale (`85%–130%`), top margin, surface modes, idle opacity (`5%–100%`), island opacity (`20%–100%`), **Idle Weather & Temperature pill**, and **9 display languages** (`English`, `Bahasa Indonesia`, `日本語`, `한국어`, `简体中文`, `Tiếng Việt`, `Español`, `Français`, `Deutsch`).
  - **Beat-Reactive Album Aura & Gemini RGB Halo:** Outer luminous glow follows your music beat and album art palette while playing, displays a refined rotating Gemini RGB halo when a music app is open, and hides cleanly when expanded or in full idle.
  - **RAM & CPU Optimized:** Workstation GC memory conservation, WebView2 low memory target level, adaptive polling timers, and Toolhelp32 music app detection for minimal background overhead.
  - **Multi-Activity Split Bubble, Command Palette, Morning Briefing & Fullscreen Auto-Hide:** Transient popups for volume, brightness, battery, Bluetooth, Caps Lock/mic mute, alarms, and notifications; automatically hides over fullscreen games/videos while staying summonable via global hotkeys.
- **Spotify-Style Dynamic Media HUD & Synced Lyrics**
  - Connects to Windows **SMTC** (Spotify, browsers, media players) with Play/Pause, Next, Previous, Seek bar, album art, and blurred album-art glow.
  - **Synced Lyrics (`.lrc`) & Multi-Script Support:** Progressive typing-text lyrics in the compact pill and expandable card, supporting Latin and non-Latin scripts (Japanese, Korean, Chinese, Vietnamese, Thai, etc.) via LRCLIB + `lyrics.ovh` with offline caching in `%LOCALAPPDATA%\MyPartner\lyrics_cache\`.
- **MP Workspace (Spatial Frosted / Bubble Glass Window)**
  - Frameless Windows DWM per-pixel transparent window (`Light | Dark` polarity, `Clear`, `Acrylic`, `Mica`, and frosted `Bubble` textures, independent background & UI opacity, **Stealth Mode**) with **full 9-language parent sync** and **6 dedicated tools**:
    - **Animated Weather:** Free Open-Meteo Forecast + Air Quality (`US AQI`, `PM2.5`, `PM10`), 24-hour & 7-day forecasts, wind, UV, pressure, visibility, sunrise/sunset, city search, IP geolocation, and GPU-composited rain/drizzle/storm/fog/snow/sun sky animations.
    - **Topic Notebooks (NotebookLM-Style):** SQLite-backed collections of local files (`PDF`, `DOCX`, `XLSX`, `PPTX`, code, text, images), DPAPI-encrypted Markdown notes, and verified `http/https` web links with grid/list views, search, custom covers, and Island note promotion.
    - **Full Agenda & Offline OCR Schedule Scan:** Local event management, `.ics` calendar import (`RRULE`), and 100% offline PDF/Photo schedule scanning (Windows OCR) with a confirmation checklist.
    - **Keyless All-Language Translator (`Ctrl+Alt+T` & `Ctrl+Alt+S`):** Instant translation across 79+ world languages and style presets with zero API key setup required; includes clipboard-preserving **Select-to-Translate** and multi-DPI **Screen-Snip OCR** fallback.
    - **Document Studio:** Local Markdown templates (`Summary`, `Study Guide`, `Excel Table`) with native `.pdf`, `.docx`, and `.xlsx` export (CJK-complete PDF fidelity and CWE-1236 formula-injection protection).
    - **Live Auto-Transcript & OBS/TikTok Subtitle Studio:** Local **Whisper.net** engine (GPU Vulkan / CPU) with automatic language detection, lossless anti-aliased 16 kHz resampling, configurable **word / N-word vs sentence cadence** (3–5s silence pause split), optional live bilingual translation, and a transparent Spotify-style subtitle overlay served locally on `127.0.0.1` compatible with **OBS Studio, TikTok Live, and YouTube Live**.
- **Multi-Track Focus Soundscape Mixer, Pomodoro & Wellness (`Focus`)**
  - **7 Polyphonic Studio Channels:** Mix **Rain**, **Brown Noise**, **White Noise**, **Café**, **Lo-Fi**, **Relaxation**, and **Jazz** simultaneously with independent per-channel volume sliders and seamless equal-power crossfaded audio buffers.
  - Configurable **Pomodoro** focus/break timers (optional auto-pause media), concurrent countdown timers, stopwatch with laps, recurring alarms (`Snooze` / `Dismiss`), and wellness reminders (Water, Eye Break, Stretch).
- **Bluetooth Battery, Audio Output Switcher, File Shelf, Hidden Calculator & Privacy**
  - **Connected Bluetooth Battery Indicators** across the System tab, Live tab, and collapsed Idle Pill, plus a quick **Audio Output Switcher**, laptop WMI / DDC/CI brightness control, live CPU/RAM/Battery/Network stats, and Camera/Microphone active indicators.
  - **File Shelf & Encrypted Clipboard History:** Drag & drop temporary files onto the pill, and encrypted text/sanitized image clipboard history that automatically excludes password-manager payloads.
  - **Hidden Daily Calculator (`Ctrl+Alt+C`):** 100% offline recursive-descent evaluator with **Standard**, **Scientific**, and 64-bit **Programmer** (`HEX` / `DEC` / `OCT` / `BIN`) modes.
- **Built-in Auto-Updater & Dual-Mode Start with Windows**
  - Automatically checks GitHub Releases for updates with **SHA-256 checksum verification** (fail-closed) and HTTPS GitHub host allowlisting.
  - Offers an in-app **Update Now** / **Ask Me Later** banner plus a **Software Updates** toggle in Settings (`Ask me first` vs `Auto-Update`).
  - Dual-mode **Start with Windows** works in both standalone `.exe` installs (Registry `HKCU\...\Run`) and packaged MSIX installs (`StartupTask`).
- **v3.0.0 Paket All-Rounder (Lightweight Native WPF & Local LAN Security)**
  - **Per-App Volume Mixer:** Native Windows Core Audio (`IAudioSessionManager2`) per-app sliders & mute toggles inside the System tab.
  - **Native WPF Desktop Widgets Layer:** Zero-WebView2 frosted-glass desktop widgets (`CornerRadius=22`) — **Greeting + Digital & Live Vector Analog Clock**, **Rounded-Square Art + Waveform Music**, and **Weather & Pill-Rounded System Monitor** — pinned at `HWND_BOTTOM`, click-through when locked, draggable in Edit Mode, auto-paused in fullscreen (**0 MB RAM when disabled**).
  - **Full-Screen Kinetic Lyrics Stage (Drapeo Edition):** On-demand native WPF `60–144 fps` VSync lyrics stage with alternating *Hero Monument* & *Stacked Tower* poster layouts, dual parallax ghost watermarks, **4 Looks × 4 Animations**, hotkeys **`L` / `A`**, Settings → Appearance customization, and an interactive **40-bar waveform scrubber pill** (**0 MB RAM when closed**; hides Island & Widgets while open).
  - **Drapeo Dynamic Island Media & Glass Polish:** Now Playing card upgraded with a **36-bar interactive vertical audio waveform scrubber**, obsidian liquid-glass rim sheen (zero CSS `backdrop-filter`), and smoother spring transitions.
  - **Send to Phone (Offline QR Local Wi-Fi Drop):** Zero-cloud ephemeral RFC1918 `TcpListener` server with offline ISO/IEC 18004 QR SVG, 256-bit constant-time tokens, symlink rejection, strict security headers, 5-minute TTL, and max-3-download auto-stop.
  - **1-Click Looks Presets & Clipboard Filters:** 5 coordinated visual presets (*Minimal Glass*, *Midnight Cyber*, *Cozy Lo-Fi*, *Pixel Retro*, *Clean Light*), `All / Text / Links / Images` clipboard filter tabs, and `5 / 10 / 25 / 45 min` quick timers.
- **Security & Privacy**
  - Zero telemetry, zero cloud account required.
  - Sensitive notes, clipboard payloads, and notebook notes are encrypted at rest with **Windows DPAPI** (`DataProtectionScope.CurrentUser`).
  - Password-manager clipboard entries (`ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory = 0`) are automatically skipped.
  - Subtitle overlay HTTP server binds strictly to loopback `127.0.0.1`.
  - Release installers are built by isolated GitHub Actions jobs with SHA-256 checksums (`SHA256SUMS.txt`).

### Project Structure

```text
MyPartner/
├── .github/
│   └── workflows/
│       └── release.yml             # Hardened CI/CD build & GitHub Release workflow
├── docs/
│   ├── plans/                      # Implementation plans
│   └── specs/                      # Architecture & design specifications
├── packaging/
│   ├── Assets/                     # Store / Start Menu PNG icons
│   ├── AppxManifest.xml            # Optional hybrid Windows Sparse Package manifest
│   ├── Build-Installer.ps1         # Self-contained publish + ZIP + Inno Setup + SHA256SUMS
│   ├── Install-MyPartner.ps1       # Automated source build, register & launch script
│   ├── MyPartner.iss               # Inno Setup 6 installer & unins000.exe definition
│   ├── New-DevCert.ps1             # Local dev certificate helper (.certs/ is gitignored)
│   ├── Register-HybridIdentity.ps1 # Optional best-effort MSIX identity helper for .exe
│   ├── Register-SparsePackage.ps1  # Sparse Package registration for source installs
│   ├── Uninstall-MyPartner.ps1     # One-command uninstaller for source installs
│   └── Update-MyPartner.ps1        # One-command git pull + rebuild updater
├── src/
│   ├── MyPartner.Core/             # Domain logic, SQLite, DPAPI, update & security guards
│   ├── MyPartner.Host/             # .NET 9 WPF + Win32 + WebView2 native desktop host
│   └── MyPartner.UI/               # React + TypeScript + Tailwind Island, Workspace & Settings
├── tests/
│   ├── MyPartner.Core.Tests/       # Core unit & security tests (xUnit)
│   └── MyPartner.Host.Tests/       # Host interop, service & packaging tests (xUnit)
├── build-installer.cmd             # Local release builder launcher
├── install.cmd                     # Source installer launcher
├── uninstall.cmd                   # Source uninstaller launcher
├── update.cmd                      # Source updater launcher
├── CHANGELOG.md
└── MyPartner.sln
```

### Installation (Recommended — One-Click `.exe` Installer)

1. Go to [**GitHub Releases → Latest**](https://github.com/XZERO-0509/MyPartner/releases/latest).
2. Download **`MyPartner-Setup-x64.exe`** *(or `MyPartner-Portable-x64.zip` for a no-install folder)*.
3. Run **`MyPartner-Setup-x64.exe`** and follow the wizard.
   - **No .NET SDK, Node.js, Git, or Windows Developer Mode required** (self-contained `.NET 9` build).
   - Automatically verifies integrity and installs to `%LOCALAPPDATA%\Programs\MyPartner\`.
   - Registers Start Menu shortcut (optional Desktop shortcut) and clean uninstall support.
4. *(Optional)* Verify your download against `SHA256SUMS.txt`:
   ```powershell
   Get-FileHash .\MyPartner-Setup-x64.exe -Algorithm SHA256
   ```

> **Note:** First-time unsigned community builds may show a Windows SmartScreen prompt (`Windows protected your PC`). Click **More info → Run anyway** only if you downloaded directly from this official GitHub repository and verified the SHA-256 hash.

### Updating & Uninstalling (`.exe` Install)

- **Automatic Updates:** MyPartner checks GitHub Releases periodically and notifies you with **Update Now** or **Ask Me Later**. Switch between **Ask me first** and **Auto-Update** in **Settings → Data & Backup → Software Updates**.
- **Uninstall:** Open **Windows Settings → Apps → Installed Apps → MyPartner → Uninstall** (or run `%LOCALAPPDATA%\Programs\MyPartner\unins000.exe`).
  - Automatically stops MyPartner, removes the startup Registry entry, unregisters any optional hybrid MSIX identity, removes shortcuts and binaries.
  - **Preserves your personal data** safely in `%LOCALAPPDATA%\MyPartner`.

### Build from Source (Developers)

**Prerequisites:** Windows 10 (2004 / Build `19041+`) or Windows 11 (x64), **.NET 9 SDK**, **Node.js 22 LTS**, **Git**, and **WebView2 Evergreen Runtime**.

```powershell
winget install Git.Git Microsoft.DotNet.SDK.9 OpenJS.NodeJS.LTS
git clone https://github.com/XZERO-0509/MyPartner.git
cd MyPartner
.\install.cmd
```

> **Important Build Order (Manual):** Always run `npm --prefix src\MyPartner.UI run build` **before** `dotnet build src\MyPartner.Host\MyPartner.Host.csproj -c Release`.

- Update source install: `.\update.cmd`
- Uninstall source install: `.\uninstall.cmd` *(add `-RemoveData` to also remove `%LOCALAPPDATA%\MyPartner`)*
- Build local installer (requires Inno Setup 6): `.\build-installer.cmd`

---

<a id="bahasa-indonesia"></a>

## 🇮🇩 Bahasa Indonesia

### Ringkasan

**MyPartner** adalah aplikasi **Dynamic Island & Partner Produktivitas Personal** yang ringan dan non-intrusif untuk **Windows 10 (versi 2004 / Build 19041+) dan Windows 11**, dibangun dengan **.NET 9 (WPF + Win32 + WebView2)** dan **React + TypeScript + Tailwind CSS**, penyimpanan lokal SQLite, serta enkripsi Windows DPAPI.

### Fitur Utama

- **Dynamic Island Adaptif (`Floating Pill` & `Notch-style`), Beat Aura & 9 Bahasa**
  - Animasi *spring* halus (`Snappy`, `Balanced`, `Soft`), skala (`85%–130%`), transparansi saat idle (`5%–100%`) & opacity Island (`20%–100%`), **logo cuaca & suhu saat idle**, serta **9 bahasa UI** (`English`, `Bahasa Indonesia`, `日本語`, `한국어`, `简体中文`, `Tiếng Việt`, `Español`, `Français`, `Deutsch`).
  - **Beat-Reactive Aura & Gemini RGB Halo:** Aura cahaya mengikuti *beat* & warna sampul lagu saat diputar, menampilkan halo RGB halus ala Gemini saat aplikasi musik terbuka, dan otomatis hilang saat Island membesar atau *full idle*.
  - **Ringan & Hemat RAM/CPU:** Optimasi Workstation GC, WebView2 low memory target, timer adaptif, dan deteksi pemutar musik ringan.
- **Media HUD ala Spotify & Lirik Tersinkronisasi**
  - Integrasi Windows **SMTC** (Spotify, browser, media player) dengan tombol playback, cover album, dan lirik tersinkronisasi (`.lrc`) bergaya *typing text* yang mendukung aksara Latin, Jepang, Korea, Mandarin, Vietnam, Thailand, dll. lengkap dengan cache offline.
- **MP Workspace (Jendela Kaca Frosted / Bubble Transparan)**
  - Mengikuti bahasa pengaturan induk (9 bahasa), mendukung mode `Light | Dark`, material `Clear` / `Acrylic` / `Mica` / `Bubble`, dan **Stealth Mode**:
    - **Cuaca Lengkap Beranimasi:** Open-Meteo Forecast + Kualitas Udara (`US AQI`, `PM2.5`, `PM10`), prakiraan 24 jam & 7 hari, angin, UV, tekanan, jarak pandang, serta animasi hujan/mendung/gerimis/petir/kabut/salju/cerah.
    - **Topic Notebooks (ala NotebookLM):** Kumpulkan file lokal (`PDF`, `DOCX`, `XLSX`, `PPTX`, kode, gambar), catatan Markdown terenkripsi DPAPI, dan link `http/https` berdasarkan topik.
    - **Agenda & Scan Jadwal OCR Offline:** Impor `.ics` (`RRULE`) serta scan jadwal dari PDF/Foto 100% offline via Windows OCR dengan daftar konfirmasi.
    - **Translator Semua Bahasa Tanpa API Key (`Ctrl+Alt+T` & `Ctrl+Alt+S`):** Terjemahan instan 79+ bahasa & gaya bahasa tanpa perlu API Key, dilengkapi *Select-to-Translate* dan *Screen-Snip OCR*.
    - **Document Studio:** Template Markdown lokal dengan export asli ke `.pdf`, `.docx`, dan `.xlsx` (aman dari formula injection CWE-1236).
    - **Live Auto-Transcript & Subtitle Overlay OBS/TikTok/YouTube:** Mesin lokal **Whisper.net** (GPU Vulkan / CPU) dengan deteksi bahasa otomatis, pengaturan tampil **per kata / N kata atau per kalimat** (jeda diam 3–5 detik), terjemahan langsung, dan overlay transparan lokal (`127.0.0.1`) kompatibel OBS Studio & aplikasi live streaming.
- **Multi-Track Focus Soundscape Mixer, Pomodoro & Kesehatan (`Focus`)**
  - **7 Kanal Audio Studio yang Bisa Digabung:** Campur suara **Hujan (Rain)**, **Brown Noise**, **White Noise**, **Café**, **Lo-Fi**, **Relaxation**, dan **Jazz** secara bersamaan lengkap dengan slider volume masing-masing kanal, ditambah timer **Pomodoro**, countdown paralel, stopwatch, alarm, dan pengingat kesehatan.
- **Indikator Baterai Bluetooth, Audio Switcher, File Shelf, Kalkulator & Privasi**
  - Indikator daya **perangkat Bluetooth terhubung** (tab System, tab Live, dan pill idle), **Audio Output Switcher**, **Command Palette**, **Morning Briefing**, kontrol volume/kecerahan layar, indikator Kamera/Mic, **File Shelf**, riwayat clipboard terenkripsi (mengabaikan password manager), serta **Kalkulator Tersembunyi (`Ctrl+Alt+C`)** mode Standar/Ilmiah/Programmer.
- **Auto-Update Bawaan & Dual-Mode Start with Windows**
  - Cek pembaruan otomatis ke GitHub Releases dengan **verifikasi wajib SHA-256** dan pembatasan host HTTPS GitHub.
  - Notifikasi **Update Now** / **Ask Me Later**, serta pilihan mode **Ask me first** atau **Auto-Update** di **Settings → Data & Cadangan**.
- **Keamanan & Privasi**
  - Tanpa telemetri, tanpa login akun. Data sensitif dienkripsi lokal memakai **Windows DPAPI**. Server overlay subtitle hanya mengikat ke `127.0.0.1`.

### Instalasi (Direkomendasikan — Installer 1-Klik `.exe`)

1. Buka halaman [**GitHub Releases → Latest**](https://github.com/XZERO-0509/MyPartner/releases/latest).
2. Unduh **`MyPartner-Setup-x64.exe`** *(atau `MyPartner-Portable-x64.zip` jika ingin versi tanpa instal)*.
3. Jalankan **`MyPartner-Setup-x64.exe`** dan ikuti panduan instalasi.
   - **Tidak perlu install .NET SDK, Node.js, Git, maupun mengaktifkan Developer Mode** (sudah *self-contained* `.NET 9`).
   - Terpasang di `%LOCALAPPDATA%\Programs\MyPartner\` lengkap dengan shortcut Start Menu & uninstaller resmi.
4. *(Opsional)* Cocokkan hash file dengan `SHA256SUMS.txt`:
   ```powershell
   Get-FileHash .\MyPartner-Setup-x64.exe -Algorithm SHA256
   ```

> **Catatan SmartScreen:** Jika muncul peringatan Windows SmartScreen untuk rilis komunitas yang belum bertanda tangan sertifikat berbayar, klik **More info → Run anyway** hanya bila file diunduh langsung dari repo resmi ini dan hash SHA-256 cocok.

### Cara Update & Uninstall (Versi `.exe`)

- **Update Otomatis:** MyPartner otomatis memberi tahu jika ada versi baru dengan tombol **Update Now** / **Ask Me Later**. Atur preferensi di **Settings → Data & Cadangan → Software Updates**.
- **Uninstall (`unins000.exe`):** Buka **Windows Settings → Apps → Installed Apps → MyPartner → Uninstall** (atau jalankan `%LOCALAPPDATA%\Programs\MyPartner\unins000.exe`). Shortcut, Registry Startup, dan file program dihapus bersih sementara data pribadi Anda tetap aman di `%LOCALAPPDATA%\MyPartner`.

### Build dari Source Code (Developer)

```powershell
winget install Git.Git Microsoft.DotNet.SDK.9 OpenJS.NodeJS.LTS
git clone https://github.com/XZERO-0509/MyPartner.git
cd MyPartner
.\install.cmd
```

*(Update: `.\update.cmd` · Uninstall: `.\uninstall.cmd` · Build installer lokal dengan Inno Setup 6: `.\build-installer.cmd`.)*

---

<a id="日本語"></a>

## 🇯🇵 日本語 (Japanese)

### 概要

**MyPartner** は、**Windows 10（2004 / Build 19041以降）および Windows 11** 向けの軽量 **Dynamic Island ＆ パーソナル生産性パートナー** デスクトップアプリです。**.NET 9（WPF + Win32 + WebView2）** と **React + TypeScript + Tailwind CSS** で構築され、ローカル SQLite と Windows DPAPI 暗号化を採用しています。

### 主な機能

- **アダプティブ Dynamic Island（`Floating Pill` / `Notch-style`）・ビート連動オーラ・9言語対応**
  - スプリング物理アニメーション、アイドル透過、**アイドル時の天気＆気温表示**、音楽のビートとジャケット色に連動するオーラ＆Gemini 風 RGB ハロー、RAM/CPU 最適化に対応。
- **Spotify 風メディア HUD ＆ 同期歌詞**
  - Windows **SMTC** 連携、日本語・韓国語・中国語・ベトナム語等の多言語 `.lrc` 同期歌詞表示＆オフラインキャッシュ。
- **MP Workspace（フロスト／バブルガラスウィンドウ）**
  - 9言語自動同期。**アニメーション天気**（Open-Meteo + AQI）、**トピック別ノートブック**（NotebookLM 風）、**予定表＆PDF/画像 OCR スキャン**、**APIキー不要の多言語翻訳**（`Ctrl+Alt+T` / `Ctrl+Alt+S` OCR）、**ドキュメント出力**（`.pdf` / `.docx` / `.xlsx`）、**ライブ自動文字起こし＆OBS/TikTok/YouTube 対応字幕オーバーレイ**（ローカル Whisper.net、`127.0.0.1` 限定）。
- **マルチトラック集中サウンドミキサー（7ch）・Pomodoro・健康リマインダー**
  - Rain / Brown / White / Café / Lo-Fi / Relaxation / Jazz を同時再生＆個別音量調整。
- **Bluetooth バッテリー表示・オーディオ出力切替・隠し電卓（`Ctrl+Alt+C`）・ファイルシェルフ・プライバシー保護**
- **内蔵自動アップデート（SHA-256 検証必須）＆ Windows 起動時自動実行**
  - **Update Now** / **Ask Me Later** 通知と **Ask me first** / **Auto-Update** 切替を搭載。

### インストール（推奨：ワンクリック `.exe`）

1. [**GitHub Releases → Latest**](https://github.com/XZERO-0509/MyPartner/releases/latest) から **`MyPartner-Setup-x64.exe`**（または `MyPartner-Portable-x64.zip`）をダウンロードして実行します。
2. **.NET SDK / Node.js / 開発者モード不要**。アンインストールは **Windows 設定 → アプリ → MyPartner**（または `unins000.exe`）から実行でき、`%LOCALAPPDATA%\MyPartner` の個人データは保持されます。

### ソースからビルド（開発者向け）

```powershell
git clone https://github.com/XZERO-0509/MyPartner.git
cd MyPartner
.\install.cmd
```

*(更新：`.\update.cmd` · アンインストール：`.\uninstall.cmd` · インストーラー生成：`.\build-installer.cmd`)*

---

<a id="tiếng-việt"></a>

## 🇻🇳 Tiếng Việt (Vietnamese)

### Tổng quan

**MyPartner** là ứng dụng desktop **Dynamic Island & Trợ lý Năng suất Cá nhân** gọn nhẹ cho **Windows 10 (2004 / Build 19041+) và Windows 11**, xây dựng bằng **.NET 9 (WPF + Win32 + WebView2)** và **React + TypeScript + Tailwind CSS**, lưu trữ cục bộ SQLite và mã hóa Windows DPAPI.

### Tính năng chính

- **Dynamic Island thích ứng (`Floating Pill` & `Notch-style`), Aura theo nhịp nhạc & 9 ngôn ngữ**
  - Chuyển động lò xo mượt mà, độ mờ khi chờ, hiển thị **thời tiết & nhiệt độ khi idle**, **aura theo beat & màu bìa album**, halo RGB kiểu Gemini và tối ưu RAM/CPU.
- **Trình phát Media kiểu Spotify & Lời bài hát đồng bộ**
  - Kết nối Windows **SMTC**, lời đồng bộ (`.lrc`) hỗ trợ tiếng Việt có dấu, Nhật, Hàn, Trung... và cache ngoại tuyến.
- **MP Workspace (Cửa sổ kính mờ / Bubble Glass)**
  - Đồng bộ đủ 9 ngôn ngữ: **Thời tiết động** (Open-Meteo + AQI), **Notebook theo chủ đề** (kiểu NotebookLM), **Lịch trình & OCR ngoại tuyến**, **Dịch mọi ngôn ngữ không cần API key** (`Ctrl+Alt+T` / `Ctrl+Alt+S`), **Xuất tài liệu** (`.pdf` / `.docx` / `.xlsx`), và **Phụ đề trực tiếp / Auto-Transcript** (Whisper.net cục bộ + overlay trong suốt cho **OBS / TikTok Live / YouTube** trên `127.0.0.1`).
- **Bộ trộn âm thanh tập trung 7 kênh, Pomodoro & Sức khỏe**
  - Phối trộn đồng thời Rain, Brown, White, Café, Lo-Fi, Relaxation và Jazz với thanh âm lượng riêng.
- **Pin thiết bị Bluetooth, Chuyển đổi đầu ra âm thanh, Kệ tệp, Máy tính ẩn (`Ctrl+Alt+C`) & Quyền riêng tư**
- **Tự động cập nhật (bắt buộc xác thực SHA-256) & Khởi động cùng Windows**
  - Thông báo **Update Now** / **Ask Me Later** và chế độ **Ask me first** / **Auto-Update** trong Cài đặt.

### Cài đặt (Khuyên dùng — File cài đặt `.exe`)

1. Tải **`MyPartner-Setup-x64.exe`** *(hoặc `MyPartner-Portable-x64.zip`)* tại [**GitHub Releases → Latest**](https://github.com/XZERO-0509/MyPartner/releases/latest) và chạy cài đặt.
2. **Không cần .NET SDK, Node.js hay Developer Mode.** Gỡ cài đặt dễ dàng tại **Windows Settings → Apps → MyPartner** (hoặc `unins000.exe`), dữ liệu cá nhân tại `%LOCALAPPDATA%\MyPartner` luôn được giữ an toàn.

### Build từ mã nguồn (Nhà phát triển)

```powershell
git clone https://github.com/XZERO-0509/MyPartner.git
cd MyPartner
.\install.cmd
```

*(Cập nhật: `.\update.cmd` · Gỡ cài đặt: `.\uninstall.cmd` · Đóng gói installer: `.\build-installer.cmd`)*
