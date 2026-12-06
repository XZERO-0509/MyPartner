# MyPartner

A non-intrusive, Apple-inspired **Dynamic Island & Personal Productivity Partner** for **Windows 10 (version 2004 / Build 19041+) and Windows 11**.

Built with **.NET 9 (WPF + Win32 + WebView2)** and **React + TypeScript + Tailwind CSS**, using local SQLite persistence and Windows DPAPI encryption.

> **Language / Bahasa / 言語 / Ngôn ngữ:** [English (Main)](#english) · [Bahasa Indonesia](#bahasa-indonesia) · [日本語](#日本語) · [Tiếng Việt](#tiếng-việt)

---

<a id="english"></a>

## 🇬🇧 English (Main)

### Overview

**MyPartner** brings a floating pill or notch-style Dynamic Island to the top of your Windows desktop without stealing focus or blocking mouse clicks behind transparent regions (`SetWindowRgn` + `WS_EX_LAYERED` precision hit-testing).

### Key Features

- **Adaptive Dynamic Island (`Floating Pill` & `Notch-style`) & 9 UI Languages**
  - Smooth spring animations (`Snappy`, `Balanced`, `Soft`) with customizable scale (`85%–130%`), top margin, rim contrast, and **9 display languages** (`English`, `Bahasa Indonesia`, `日本語`, `한국어`, `简体中文`, `Tiếng Việt`, `Español`, `Français`, `Deutsch`).
  - **Auto-Fade when Idle & Island Opacity (`20%–100%`):** Fades into a subtle translucent pill when idle (`5%–100%`, default `18%`), then reveals cleanly on hover or active events, plus overall **Island Opacity (`20%–100%`)**.
  - **Multi-Activity Split Bubble & Transient HUDs:** Displays simultaneous active tasks and temporary popups for volume, brightness, battery, Bluetooth, Caps Lock/mic mute, alarms, and notifications.
  - **Multi-Monitor & Fullscreen Auto-Hide:** Automatically hides over fullscreen games/videos while staying summonable via global hotkeys.
- **Spotify-Style Dynamic Media HUD & Synced Lyrics**
  - Connects to Windows **SMTC** (Spotify, browsers, media players) with Play/Pause, Next, Previous, Seek bar, album art, and dynamic blurred album-art background glow.
  - **Synced Lyrics (`.lrc`) & Multi-Script Support:** Expanded lyrics stay collapsed by default behind the **Lyrics** button, compact pill displays progressive **typing-text** lyrics, and LRCLIB + `lyrics.ovh` lookup supports Latin and non-Latin tracks (Japanese, Korean, Chinese, Vietnamese, Thai, etc.) with offline caching in `%LOCALAPPDATA%\MyPartner\lyrics_cache\`.
- **Focus, Pomodoro, Timers & Wellness (`Focus`)**
  - Configurable Pomodoro focus/break timers with session stats and optional auto-pause media.
  - Concurrent countdown timers, stopwatch with laps, recurring alarms (`Snooze` / `Dismiss`), and wellness reminders (Water, Eye Break, Stretch).
- **Offline Agenda, `.ics` Calendar & PDF/Photo Schedule Scan (`Agenda`)**
  - Local event management, offline `.ics` calendar import (including `RRULE` recurrences), and 100% offline PDF/Photo schedule scanning (English, Indonesian, and Japanese 2D weekly timetables via Windows OCR with strict input sanitization and a confirmation checklist).
- **Quick Notes (`Notes`) & Checklist**
  - Encrypted local markdown scratchpad notes with pinning and a daily checklist.
- **File Shelf & Clipboard History (`Shelf`)**
  - Drag & drop files onto the top Dynamic Island pill to hold them temporarily, then drag out to another app or open/reveal in Explorer.
  - Local encrypted text & sanitized image clipboard history with pinning and optional auto-clear on lock.
- **System Controls & Privacy Indicators (`System` & `Privacy & Security`)**
  - Volume/Mute slider, laptop WMI / external DDC/CI display brightness control, live CPU/RAM/Battery/Network pulse.
  - Real-time Camera & Microphone active indicators + **Windows Notification Bridge** with **Do Not Disturb**, per-app muting, and **Privacy Mode**.
- **Global Hotkeys, System Tray & Backup**
  - Default shortcuts: `Ctrl+Alt+Space` (Expand), `Ctrl+Alt+H` (Show/Hide), `Ctrl+Alt+F` (Focus), `Ctrl+Alt+N` (Quick Note), `Ctrl+Alt+P` (Privacy Mode), `Ctrl+Alt+C` (Hidden Calculator), `Ctrl+Alt+A` (Quick AI Overlay), `Ctrl+Alt+T` (Select-to-Translate), `Ctrl+Alt+S` (Screen-Snip Vision).
  - **Subtle Hidden Calculator (`Std` / `Sci` / `Prog`):** Low-profile bottom-right trigger (`Ctrl+Alt+C`) with Standard, Scientific, and 64-bit Programmer modes (live `HEX` / `DEC` / `OCT` / `BIN` conversion and bitwise ops).
  - **Phase 2A — Multi-Provider AI Partner, Universal Translator & Glassmorphism AI Studio:**
    - **Multi-Provider + Auto-Offline Failover:** Supports **Google Gemini** (`x-goog-api-key` + Web Research `google_search` citations + Vision), **OpenAI-Compatible** endpoints, and 100% offline **Ollama** (`127.0.0.1:11434`, recommended `gemma3:4b` or `qwen2.5:7b`) with automatic pre-token failover when offline.
    - **All-Language Translator, `Select-to-Translate` (`Ctrl+Alt+T`) & `Screen-Snip Vision` (`Ctrl+Alt+S`):** Instant translation across any world language/custom register without polluting Clipboard History, plus multi-DPI Screen-Snip Vision with offline Windows OCR fallback.
    - **Hardware-Accelerated Glassmorphism AI Studio & Native `.pdf` / `.docx` / `.xlsx` Export:** Frameless Windows DWM Acrylic/Mica workspace (`Ctrl+Alt+A` → `↗ Studio`, Always-on-Top Pin, Opacity slider) with DPAPI-encrypted sessions, confirmed **Save to Notes / Agenda / Checklist / Pomodoro** cards, and CJK-complete export to PDF, Word, and Excel.
  - Full local JSON export/import backup in **Settings → Data & Backup** (API keys stored DPAPI-encrypted locally and never exported).

### Project Structure

```text
MyPartner/
├── docs/
│   ├── plans/                 # Implementation plans
│   └── specs/                 # Architecture & design specifications
├── packaging/
│   ├── Assets/                # Packaged Store/Start Menu PNG icons
│   ├── AppxManifest.xml       # Windows Sparse Package manifest
│   ├── Install-MyPartner.ps1  # Automated prerequisite check, build, register & launch script
│   ├── New-DevCert.ps1        # Local development certificate helper
│   ├── Register-SparsePackage.ps1
│   ├── Uninstall-MyPartner.ps1 # One-command clean uninstaller script
│   └── Update-MyPartner.ps1   # One-command git pull + rebuild + update script
├── src/
│   ├── MyPartner.Core/        # Domain logic, SQLite repositories, security guards, OCR schedule parser
│   ├── MyPartner.Host/        # .NET 9 WPF + Win32 + WebView2 native desktop host
│   └── MyPartner.UI/          # React + TypeScript + Tailwind Dynamic Island & Settings UI
├── tests/
│   ├── MyPartner.Core.Tests/  # Core unit & security tests (xUnit)
│   └── MyPartner.Host.Tests/  # Host interop, service & packaging tests (xUnit)
├── .editorconfig
├── .gitattributes
├── .gitignore
├── CHANGELOG.md
├── install.cmd                # One-command cross-laptop Windows installer launcher
├── uninstall.cmd              # One-command Windows uninstaller launcher
├── update.cmd                 # One-command cross-laptop updater launcher
└── MyPartner.sln
```

### System Requirements

- **OS:** Windows 10 version 2004 (Build `19041`) or newer, or Windows 11 (x64)
- **.NET 9 SDK** *(required to build from source — Desktop Runtime alone is not sufficient)* ([Microsoft .NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0))
- **Node.js 22 LTS (`22.12+` recommended; `20+` supported for build)** & **npm** ([nodejs.org](https://nodejs.org/))
- **Git** (or **Code → Download ZIP** on GitHub)
- **Microsoft Edge WebView2 Evergreen Runtime** (pre-installed on modern Windows 10/11; otherwise install from [Microsoft WebView2](https://developer.microsoft.com/en-us/microsoft-edge/webview2/))

> **Quick prerequisite install on a fresh Windows PC (PowerShell / Terminal):**
> ```powershell
> winget install Git.Git Microsoft.DotNet.SDK.9 OpenJS.NodeJS.LTS
> ```
> *(Restart your terminal after `winget` finishes so `git`, `dotnet`, and `npm` are in `PATH`.)*

### Quick Installation (Recommended — One Command)

1. *(Optional, for Start Menu, Startup & Notification Bridge)* Enable **Developer Mode** in Windows (`Win + I` → search **Use developer features** → toggle **Developer Mode** ON). If left OFF, the installer automatically runs MyPartner in Portable mode instead.
2. Clone (or extract ZIP) and run **`install.cmd`** (do **not** place inside `Program Files`; user folders or `C:\Apps\MyPartner` work best):

```powershell
git clone https://github.com/XZERO-0509/MyPartner.git
cd MyPartner
.\install.cmd
```

`install.cmd` automatically checks prerequisites, builds the React UI **before** the .NET 9 Host, bypasses PowerShell `ExecutionPolicy` / ZIP warnings, stages outside `OneDrive` if needed, registers the Sparse Package (`MyPartner.Desktop`), and launches MyPartner.

- To install to a permanent folder: `.\install.cmd -InstallDir C:\Apps\MyPartner`
- To force Portable mode (no Sparse Package / no Developer Mode): `.\install.cmd -Portable`

### Manual Step-by-Step Installation

> **Important Build Order:** Always build `src\MyPartner.UI` **before** `dotnet build`, so `ui-dist` is copied alongside `MyPartner.Host.exe`.

1. **Enable Windows Developer Mode:** `Win + I` → **Use developer features** → **Developer Mode = ON**.
2. **Build UI & .NET 9 Host:**
   ```powershell
   git clone https://github.com/XZERO-0509/MyPartner.git
   cd MyPartner

   npm --prefix src\MyPartner.UI ci
   npm --prefix src\MyPartner.UI run build
   dotnet build src\MyPartner.Host\MyPartner.Host.csproj -c Release
   ```
3. **Register the Sparse Package** (Option A: directly from `bin\Release`; or Option B: copy to `C:\Apps\MyPartner` first):
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\packaging\Register-SparsePackage.ps1 -Configuration Release
   ```
   *(Or copy `src\MyPartner.Host\bin\Release\net9.0-windows10.0.19041.0\*` to `C:\Apps\MyPartner` and pass `-ExternalLocation "C:\Apps\MyPartner"`.)*
4. **Launch & Configure:** Search **MyPartner** in the **Start Menu**, then double-click the **MyPartner** tray icon (bottom-right taskbar) → **Open Settings**.

### Alternative: Portable / Unpackaged Mode (No Developer Mode Required)

After building UI + Host (`npm --prefix src\MyPartner.UI run build` then `dotnet build ... -c Release`), run directly:

```powershell
.\src\MyPartner.Host\bin\Release\net9.0-windows10.0.19041.0\MyPartner.Host.exe
```

*Limitation in unpackaged mode:* Windows restricts `StartupTask` (Launch on Startup) and `UserNotificationListener` (Notification Bridge) to apps with Package Identity. All other modules work normally, storing local data under `%LOCALAPPDATA%\MyPartner\`.

### Updating

- **Fastest Way — Direct from MyPartner (No need to hunt for folders):**
  1. Double-click the **MyPartner** icon in the **System Tray** → **Data & Backup** → click **Update MyPartner** (or click **Open Install Folder** to jump directly to `update.cmd`).
  2. Or right-click the **MyPartner** icon in the **System Tray** → **Open Install Folder** → double-click **`update.cmd`**.
- **Via Terminal (`git clone` install):**
  Open PowerShell inside your `MyPartner` folder and run:
  ```powershell
  .\update.cmd
  ```
  `update.cmd` automatically stops the running app, runs `git pull --ff-only origin main`, rebuilds the React UI + .NET 9 Release host, updates the Sparse Package, and relaunches MyPartner.
  *(If you used a custom folder such as `C:\Apps\MyPartner`, run `.\update.cmd -InstallDir C:\Apps\MyPartner`.)*
- **If installed via GitHub ZIP (without Git):**
  Click **Open Install Folder**, download the latest ZIP from GitHub → extract/overwrite the folder → run `.\install.cmd`.
- **All personal data stays intact:** Your Agenda events, Notes, Checklist, Settings, and Lyrics cache live in Windows AppData (`LocalState` / `%LOCALAPPDATA%\MyPartner`) and are **not** overwritten by updates (you can also jump straight there via **Data & Backup → Open Data Folder**).

### Troubleshooting

- **Script blocked (`running scripts is disabled` / Security Warning):** Always use `.\install.cmd` or run with `-ExecutionPolicy Bypass`:
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File .\packaging\Register-SparsePackage.ps1 -Configuration Release
  ```
- **Error `0x80073CFF`:** Windows **Developer Mode** is OFF. Turn it ON under **Use developer features**, or run Portable mode (`.\install.cmd -Portable`).
- **`dotnet` error (`SDK not found` / `CS...`):** Ensure **.NET 9 SDK** (not only Desktop Runtime) is installed (`dotnet --list-sdks`).
- **App opens blank / `ui-dist` not found:** `dotnet build` was run before `npm --prefix src\MyPartner.UI run build`. Re-run `.\install.cmd` or rebuild UI first, then `dotnet build`.
- **PowerShell 7 (`pwsh`) `Appx` error:** Both `install.cmd` and `Register-SparsePackage.ps1` now handle PowerShell 5.1 / 7 automatically.
- **Cloned inside `OneDrive`:** Windows AppX registration often fails inside cloud-synced OneDrive folders. Use `.\install.cmd` (auto-stages in `%LOCALAPPDATA%\MyPartnerApp`) or `-InstallDir C:\Apps\MyPartner`.
- **Start Menu icon shows a generic/gray icon after updating:** Restart Windows Explorer so Windows refreshes its icon cache:
  ```powershell
  Stop-Process -Name explorer -Force
  ```

### Uninstall

Run the 1-command uninstaller from the repository root (stops `MyPartner.Host`, unregisters the Sparse Package, and cleans `%LOCALAPPDATA%\MyPartnerApp` if staged):

```powershell
.\uninstall.cmd
```

Optional flags:

```powershell
# Also delete unpackaged local data (%LOCALAPPDATA%\MyPartner)
.\uninstall.cmd -RemoveData

# Also remove a custom install directory (e.g., C:\Apps\MyPartner)
.\uninstall.cmd -InstallDir C:\Apps\MyPartner
```

<details>
<summary>Manual uninstall fallback</summary>

1. Right-click the **MyPartner** icon in the System Tray → **Quit**.
2. Unregister the Sparse Package:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\packaging\Register-SparsePackage.ps1 -Unregister
   ```
3. Delete `C:\Apps\MyPartner` or `%LOCALAPPDATA%\MyPartnerApp` (if used) and optionally remove `%LOCALAPPDATA%\MyPartner\`.

</details>

---

<a id="bahasa-indonesia"></a>

## 🇮🇩 Bahasa Indonesia

### Ringkasan

**MyPartner** adalah aplikasi **Dynamic Island & Partner Produktivitas Personal** yang ringan dan non-intrusif untuk **Windows 10 (versi 2004 / Build 19041+) dan Windows 11**.

Dibangun menggunakan **.NET 9 (WPF + Win32 + WebView2)** dan **React + TypeScript + Tailwind CSS**, dengan penyimpanan lokal SQLite serta enkripsi Windows DPAPI.

### Fitur Utama

- **Dynamic Island Adaptif (`Floating Pill` & `Notch-style`) & 9 Bahasa**
  - Animasi *spring* halus (`Snappy`, `Balanced`, `Soft`), skala (`85%–130%`), jarak tepi atas, garis tepi, serta **9 pilihan bahasa UI** (`English`, `Bahasa Indonesia`, `日本語`, `한국어`, `简体中文`, `Tiếng Việt`, `Español`, `Français`, `Deutsch`).
  - **Transparan Saat Idle & Pengaturan Opacity (`20%–100%`):** Meredup saat idle (`5%–100%`, default `18%`) dan muncul penuh saat kursor diarahkan ke atas.
  - **Split Bubble & Transient HUD:** Menampilkan 2 aktivitas sekaligus serta popup cepat untuk volume, kecerahan layar, baterai, Bluetooth, Caps Lock/Mic Mute, alarm, dan notifikasi.
  - **Multi-Monitor & Auto-Hide Fullscreen:** Otomatis bersembunyi saat game atau video layar penuh, tetap bisa dipanggil lewat hotkey.
- **Media HUD ala Spotify & Lirik Tersinkronisasi**
  - Terhubung ke **Windows SMTC** (Spotify, browser, media player) lengkap dengan kontrol playback, cover album, dan cahaya latar warna sampul album.
  - **Lirik Tersinkronisasi (`.lrc`) & Dukungan Multi-Aksara:** Lirik penuh tersembunyi secara default di balik tombol **Lyrics**, pill mini menampilkan lirik berjalan bergaya **typing text**, serta pencarian LRCLIB + `lyrics.ovh` mendukung lagu beraksara non-Latin (Jepang, Korea, Mandarin, Vietnam, Thailand, dll.) lengkap dengan cache offline di `%LOCALAPPDATA%\MyPartner\lyrics_cache\`.
- **Fokus, Pomodoro, Timer & Kesehatan (`Focus`)**
  - Timer Pomodoro dengan statistik sesi dan opsi jeda media otomatis, timer hitung mundur paralel, stopwatch, alarm (*Snooze* / *Dismiss*), serta pengingat minum air, istirahat mata, dan peregangan.
- **Agenda, Kalender `.ics` & Scan Jadwal PDF/Foto (`Agenda`)**
  - Kelola jadwal harian, impor kalender `.ics` offline (`RRULE`), dan scan jadwal kuliah/kegiatan dari PDF atau foto 100% offline via Windows OCR dengan daftar centang konfirmasi.
- **Catatan Cepat (`Notes`), Kalkulator Tersembunyi (`Ctrl+Alt+C`), File Shelf & Privasi**
  - Catatan Markdown terenkripsi, **Kalkulator Tersembunyi** samar di pojok kanan bawah (mode Standar, Ilmiah, & Programmer **HEX / DEC / OCT / BIN** 64-bit), File Shelf *drag & drop*, riwayat clipboard terenkripsi, kontrol volume/kecerahan layar, indikator Kamera/Mikrofon aktif, **Notification Bridge**, serta Export/Import JSON.
- **Phase 2A — Partner AI Multi-Provider, Penerjemah Universal & AI Studio Glassmorphism (`Ctrl+Alt+A` / `T` / `S`)**
  - **Multi-Provider + Failover Otomatis Offline:** Mendukung **Google Gemini** (Web Research `google_search` + sitasi), **OpenAI-Compatible**, dan **Ollama Local** 100% offline (`gemma3:4b` / `qwen2.5:7b`) dengan perpindahan otomatis saat internet terputus.
  - **Terjemah Semua Bahasa (`Ctrl+Alt+T`) & Screen-Snip Vision (`Ctrl+Alt+S`):** Terjemahkan teks terpilih atau tangkapan layar rumus/kanji Jepang (fallback otomatis Windows OCR offline) ke bahasa/gaya bahasa apa saja tanpa mengotori riwayat clipboard.
  - **AI Studio Transparan & Export `.pdf` / `.docx` / `.xlsx`:** Jendela glassmorphism Windows DWM Acrylic/Mica ringan (`60–120fps`), pin *Always on Top*, dan export laporan rapi ke PDF, Word, maupun Excel.

### Kebutuhan Sistem

- **OS:** Windows 10 versi 2004 (Build `19041`) ke atas, atau Windows 11 (x64)
- **.NET 9 SDK** *(wajib SDK untuk build dari source code — Desktop Runtime saja tidak cukup)*
- **Node.js 22 LTS (`22.12+` disarankan; `20+` cukup untuk build)** & **npm**
- **Git** (atau Download ZIP dari GitHub)
- **Microsoft Edge WebView2 Evergreen Runtime** (umumnya sudah terpasang di Windows 10/11 modern)

> **Install cepat semua kebutuhan di laptop baru (lewat PowerShell / Terminal):**
> ```powershell
> winget install Git.Git Microsoft.DotNet.SDK.9 OpenJS.NodeJS.LTS
> ```
> *(Tutup dan buka ulang terminal setelah selesai agar `git`, `dotnet`, dan `npm` terbaca.)*

### Instalasi Cepat (Direkomendasikan — 1 Perintah)

1. *(Opsional agar masuk Start Menu, Launch on Startup & Notification Bridge)* Nyalakan **Developer Mode** di Windows (`Win + I` → cari **Use developer features** → aktifkan **Developer Mode**). Jika tidak dinyalakan, installer otomatis menjalankan mode Portable.
2. Clone repo (atau ekstrak ZIP) lalu jalankan **`install.cmd`**:

```powershell
git clone https://github.com/XZERO-0509/MyPartner.git
cd MyPartner
.\install.cmd
```

Skrip `install.cmd` otomatis mengecek dependensi, membuild React UI **sebelum** .NET 9 Host, melewati blokir `ExecutionPolicy`, menyalin keluar dari folder `OneDrive` bila perlu, mendaftarkan Sparse Package, lalu menjalankan **MyPartner**.

- Pasang ke folder permanen: `.\install.cmd -InstallDir C:\Apps\MyPartner`
- Pakai mode Portable tanpa Sparse Package: `.\install.cmd -Portable`

### Instalasi Manual (Langkah demi Langkah)

> **Urutan Penting:** Selalu jalankan `npm --prefix src\MyPartner.UI run build` **sebelum** `dotnet build`, agar folder `ui-dist` ikut tersalin.

1. Nyalakan **Developer Mode** di Windows (**Use developer features**).
2. Clone & Build:
   ```powershell
   git clone https://github.com/XZERO-0509/MyPartner.git
   cd MyPartner

   npm --prefix src\MyPartner.UI ci
   npm --prefix src\MyPartner.UI run build
   dotnet build src\MyPartner.Host\MyPartner.Host.csproj -c Release
   ```
3. Daftarkan aplikasi:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\packaging\Register-SparsePackage.ps1 -Configuration Release
   ```
4. Buka **Start Menu** → cari **MyPartner**, lalu klik ganda ikon di **System Tray** untuk membuka Settings.

### Mode Alternatif: Portable / Tanpa Developer Mode

```powershell
.\src\MyPartner.Host\bin\Release\net9.0-windows10.0.19041.0\MyPartner.Host.exe
```

### Cara Update

- **Cara Paling Praktis — Langsung dari Aplikasi MyPartner (Tidak Perlu Cari Folder):**
  1. Klik ganda ikon **MyPartner** di **System Tray** → **Data & Cadangan** → klik **Update MyPartner** (atau klik **Buka Folder Instalasi** untuk langsung membuka lokasi `update.cmd`).
  2. Atau klik kanan ikon **System Tray MyPartner → Open Install Folder** → klik dua kali **`update.cmd`**.
- **Lewat Terminal (jika dulu `git clone`):**
  Buka PowerShell di folder `MyPartner` lalu jalankan:
  ```powershell
  .\update.cmd
  ```
  *(Jika memakai folder khusus seperti `C:\Apps\MyPartner`, jalankan `.\update.cmd -InstallDir C:\Apps\MyPartner`.)*
- **Jika dulu install lewat Download ZIP (tanpa Git):**
  Klik **Buka Folder Instalasi**, unduh ZIP terbaru dari GitHub → ekstrak/timpa folder lama → jalankan `.\install.cmd`.
- **Data pribadi aman:** Semua Agenda, Catatan, Checklist, Pengaturan, dan cache lirik tersimpan di Windows AppData (`LocalState` / `%LOCALAPPDATA%\MyPartner`) dan **tidak akan hilang** saat update (bisa juga langsung dibuka lewat **Data & Cadangan → Buka Folder Data**).

### Pemecahan Masalah & Uninstall

- **Skrip `.ps1` diblokir ExecutionPolicy / hasil Download ZIP:** Gunakan `.\install.cmd` atau jalankan `powershell -NoProfile -ExecutionPolicy Bypass -File ...`.
- **Error `0x80073CFF`:** **Developer Mode** belum menyala — aktifkan di **Use developer features**, atau jalankan `.\install.cmd -Portable`.
- **Gagal `dotnet build` padahal sudah install .NET:** Pastikan yang terpasang adalah **.NET 9 SDK**, bukan hanya Desktop Runtime (`dotnet --list-sdks`).
- **Jendela terbuka kosong / blank:** `dotnet build` dijalankan sebelum `npm run build`. Jalankan ulang `.\install.cmd`.
- **Folder repo berada di `OneDrive`:** Windows AppX sering menolak registrasi di dalam folder sinkronisasi OneDrive. Gunakan `.\install.cmd` atau `-InstallDir C:\Apps\MyPartner`.
- **Ikon Start Menu masih abu-abu:** Jalankan `Stop-Process -Name explorer -Force`.
- **Uninstall instan (1 perintah):** Jalankan dari folder repo untuk menghentikan `MyPartner.Host`, mencopot Sparse Package, dan menghapus folder staging `%LOCALAPPDATA%\MyPartnerApp` (bila ada):
  ```powershell
  .\uninstall.cmd
  # Tambah -RemoveData untuk ikut menghapus data lokal (%LOCALAPPDATA%\MyPartner)
  .\uninstall.cmd -RemoveData
  # Tambah -InstallDir bila memakai folder instalasi custom
  .\uninstall.cmd -InstallDir C:\Apps\MyPartner
  ```
  _(Fallback manual: **klik kanan ikon System Tray → Quit**, lalu `powershell -NoProfile -ExecutionPolicy Bypass -File .\packaging\Register-SparsePackage.ps1 -Unregister`)_.

---

<a id="日本語"></a>

## 🇯🇵 日本語 (Japanese)

### 概要

**MyPartner** は、**Windows 10（バージョン 2004 / ビルド 19041 以降）および Windows 11** 向けに設計された、邪魔にならない Apple スタイルの **Dynamic Island ＆ パーソナル生産性パートナー** デスクトップアプリです。

**.NET 9（WPF + Win32 + WebView2）** と **React + TypeScript + Tailwind CSS** で構築され、ローカル SQLite と Windows DPAPI 暗号化を採用しています。

### 主な機能

- **アダプティブ Dynamic Island ＆ 9言語対応**
  - `Floating Pill` / `Notch-style`、スプリング物理アニメーション、スケール（`85%〜130%`）、不透明度（`20%〜100%`）・アイドル透過（`5%〜100%`）および **9言語 UI**（English / Bahasa Indonesia / 日本語 / 한국어 / 简体中文 / Tiếng Việt / Español / Français / Deutsch）に対応。
- **Spotify 風ダイナミック背景 ＆ 同期歌詞表示**
  - Windows **SMTC** と連携。拡大カードの歌詞はデフォルト非表示（**歌詞**ボタンで表示）、コンパクトピルではタイピング表示を採用し、日本語・韓国語・中国語・ベトナム語・タイ語など非ラテン文字楽曲の検索＆オフラインキャッシュにも対応。
- **集中タイマー（`Focus`）・オフライン予定表＆PDF/画像スキャン（`Agenda`）・メモ（`Notes`）・隠し電卓（`Ctrl+Alt+C`：標準/関数/2・8・10・16進数）・シェルフ＆クリップボード（`Shelf`）・システム／プライバシー表示**

### 動作環境

- **OS：** Windows 10 バージョン 2004（Build `19041`）以降、または Windows 11（x64）
- **.NET 9 SDK** *（ソースからのビルドには Desktop Runtime ではなく SDK が必要です）*
- **Node.js 22 LTS（`22.12+` 推奨 / ビルドは `20+` 可）＆ npm**
- **Git**（または GitHub の ZIP ダウンロード）
- **Microsoft Edge WebView2 Evergreen ランタイム**

> **新しい PC での前提ツール一括導入（PowerShell）：**
> ```powershell
> winget install Git.Git Microsoft.DotNet.SDK.9 OpenJS.NodeJS.LTS
> ```
> *（インストール後にターミナルを開き直してください。）*

### クイックインストール（推奨：1コマンド）

1. *（スタートメニュー登録・自動起動・通知ブリッジを使う場合）* Windows の **開発者モード**（`Win + I` → **開発者向け機能を使う**）をオンにします。オフのままでも自動でポータブル起動します。
2. クローンして **`install.cmd`** を実行します：

```powershell
git clone https://github.com/XZERO-0509/MyPartner.git
cd MyPartner
.\install.cmd
```

- 固定フォルダへ配置：`.\install.cmd -InstallDir C:\Apps\MyPartner`
- ポータブルモード強制：`.\install.cmd -Portable`

### 手動インストール（ビルド順が重要です）

> **注意：** `dotnet build` より先に必ず `npm --prefix src\MyPartner.UI run build` を実行してください。

```powershell
git clone https://github.com/XZERO-0509/MyPartner.git
cd MyPartner

npm --prefix src\MyPartner.UI ci
npm --prefix src\MyPartner.UI run build
dotnet build src\MyPartner.Host\MyPartner.Host.csproj -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File .\packaging\Register-SparsePackage.ps1 -Configuration Release
```

### アップデート方法

- **一番簡単な方法（アプリ内から直接・フォルダを探す必要なし）：**
  1. **システムトレイ**の **MyPartner** アイコンをダブルクリック → **データとバックアップ** → **MyPartner を更新**（または **インストール先を開く**）。
  2. またはトレイアイコンを右クリック → **Open Install Folder** → **`update.cmd`** をダブルクリック。
- **ターミナルから更新（`git clone` の場合）：** `MyPartner` フォルダで `.\update.cmd` を実行します。（`C:\Apps\MyPartner` 導入時は `.\update.cmd -InstallDir C:\Apps\MyPartner`。）
- **ZIP 導入の場合：** **インストール先を開く** からフォルダを確認し、GitHub の最新 ZIP を展開して `.\install.cmd` を実行します。
- 予定・メモ・設定・歌詞キャッシュなどのローカルデータは別領域に保存されているため消えません（**データフォルダを開く** から直接開けます）。

### トラブルシューティング ＆ アンインストール

- **`ExecutionPolicy` エラー：** `.\install.cmd` または `-ExecutionPolicy Bypass` 付きで実行してください。
- **`0x80073CFF` エラー：** Windows の **開発者モード** をオンにするか、`.\install.cmd -Portable` を使用してください。
- **OneDrive フォルダ内での失敗：** `.\install.cmd`（自動で `%LOCALAPPDATA%\MyPartnerApp` に配置）または `-InstallDir C:\Apps\MyPartner` を使用してください。
- **ワンコマンド・アンインストール：** リポジトリルートから以下を実行（`MyPartner.Host` の停止、Sparse Package の登録解除、`%LOCALAPPDATA%\MyPartnerApp` の削除を自動実行）：
  ```powershell
  .\uninstall.cmd
  # ローカルデータ (%LOCALAPPDATA%\MyPartner) も削除する場合
  .\uninstall.cmd -RemoveData
  # カスタムインストール先を指定した場合
  .\uninstall.cmd -InstallDir C:\Apps\MyPartner
  ```
  _（手動手順：トレイアイコン右クリック → **Quit** 後、`powershell -NoProfile -ExecutionPolicy Bypass -File .\packaging\Register-SparsePackage.ps1 -Unregister`）_

---

<a id="tiếng-việt"></a>

## 🇻🇳 Tiếng Việt (Vietnamese)

### Tổng quan

**MyPartner** là ứng dụng desktop **Dynamic Island & Trợ lý Năng suất Cá nhân** phong cách Apple gọn nhẹ, không gây phiền cho **Windows 10 (phiên bản 2004 / Build 19041 trở lên) và Windows 11**.

Ứng dụng được xây dựng bằng **.NET 9 (WPF + Win32 + WebView2)** và **React + TypeScript + Tailwind CSS**, lưu trữ cục bộ bằng SQLite và mã hóa Windows DPAPI.

### Tính năng chính

- **Dynamic Island thích ứng (`Viên thuốc nổi` & `Kiểu Notch`) & 9 ngôn ngữ**
  - Chuyển động lò xo mượt mà (`Nhanh gọn`, `Cân bằng`, `Êm dịu`), tùy chỉnh tỷ lệ (`85%–130%`), độ sáng viền, độ mờ Island (`20%–100%`), tự làm mờ khi chờ (`5%–100%`) và **9 ngôn ngữ hiển thị** (`English`, `Bahasa Indonesia`, `日本語`, `한국어`, `简体中文`, `Tiếng Việt`, `Español`, `Français`, `Deutsch`).
  - **Hiển thị nhiều tác vụ (Split Bubble) & HUD nhanh:** Tự hiện thông báo nhỏ khi chỉnh âm lượng, độ sáng màn hình, pin, Bluetooth, Caps Lock/tắt mic, báo thức và thông báo Windows.
  - **Đa màn hình & Tự ẩn toàn màn hình:** Tự ẩn khi chơi game hoặc xem video toàn màn hình, vẫn gọi lại nhanh bằng phím tắt toàn cục.
- **Trình phát Media kiểu Spotify & Lời bài hát đồng bộ**
  - Kết nối **Windows SMTC** (Spotify, trình duyệt, trình phát nhạc) với nút Phát/Tạm dừng, Chuyển bài, thanh tua, ảnh bìa và hiệu ứng nền mờ theo màu bìa album.
  - **Lời bài hát đồng bộ (`.lrc`) & hỗ trợ đa bảng chữ cái:** Phần lời trong thẻ mở rộng mặc định được thu gọn dưới nút **Lời bài hát**, viên thuốc nhỏ hiển thị lời chạy kiểu **gõ chữ (typing text)**, hỗ trợ tốt tiếng Việt có dấu, tiếng Nhật, Hàn, Trung, Thái... qua LRCLIB + `lyrics.ovh` và lưu cache ngoại tuyến tại `%LOCALAPPDATA%\MyPartner\lyrics_cache\`.
- **Tập trung, Pomodoro, Hẹn giờ & Sức khỏe (`Focus`)**
  - Đồng hồ Pomodoro với thống kê và tùy chọn tự tạm dừng nhạc, nhiều bộ đếm ngược song song, đồng hồ bấm giờ, báo thức lặp lại và nhắc uống nước / nghỉ mắt / giãn cơ.
- **Lịch trình ngoại tuyến, nhập `.ics` & Quét lịch từ PDF/Ảnh (`Agenda`)**
  - Quản lý sự kiện cục bộ, nhập file lịch `.ics` (`RRULE`), và quét thời khóa biểu từ file **PDF / Ảnh** 100% ngoại tuyến bằng Windows OCR có danh sách đánh dấu xác nhận an toàn.
- **Ghi chú nhanh (`Notes`), Máy tính ẩn (`Ctrl+Alt+C`), Kệ tệp & Clipboard (`Shelf`), Hệ thống & Quyền riêng tư**
  - Ghi chú Markdown mã hóa cục bộ, **Máy tính ẩn** ở góc dưới phải (Cơ bản, Khoa học & Lập trình **HEX / DEC / OCT / BIN**), Kệ tệp kéo-thả, lịch sử clipboard mã hóa, thanh âm lượng & độ sáng màn hình (WMI / DDC/CI), đèn báo Camera/Mic đang dùng, **Cầu nối thông báo**, **Chế độ riêng tư** và sao lưu JSON.

### Yêu cầu hệ thống

- **Hệ điều hành:** Windows 10 phiên bản 2004 (Build `19041`) trở lên, hoặc Windows 11 (x64)
- **.NET 9 SDK** *(bắt buộc cài bản SDK để build từ mã nguồn — chỉ cài Desktop Runtime sẽ không build được)* ([Microsoft .NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0))
- **Node.js 22 LTS (khuyên dùng `22.12+`; `20+` build được)** & **npm** ([nodejs.org](https://nodejs.org/))
- **Git** (hoặc tải file ZIP từ GitHub)
- **Microsoft Edge WebView2 Evergreen Runtime** (thường có sẵn trên Windows 10/11 hiện đại)

> **Cài nhanh toàn bộ công cụ cần thiết trên máy Windows mới (PowerShell / Terminal):**
> ```powershell
> winget install Git.Git Microsoft.DotNet.SDK.9 OpenJS.NodeJS.LTS
> ```
> *(Đóng và mở lại cửa sổ terminal sau khi cài xong để nhận lệnh `git`, `dotnet`, `npm`.)*

### Cài đặt nhanh (Khuyên dùng — 1 lệnh duy nhất)

1. *(Tùy chọn, để có trong Start Menu, tự chạy khi khởi động & nhận thông báo Windows)* Bật **Developer Mode** trên Windows (`Win + I` → tìm **Use developer features** → bật **Developer Mode**). Nếu tắt, bộ cài sẽ tự động chạy ở chế độ Portable.
2. Clone mã nguồn (hoặc giải nén ZIP) rồi chạy **`install.cmd`**:

```powershell
git clone https://github.com/XZERO-0509/MyPartner.git
cd MyPartner
.\install.cmd
```

Tệp `install.cmd` sẽ tự kiểm tra công cụ cần thiết, build giao diện React **trước** khi build .NET 9 Host, tự bỏ qua chặn `ExecutionPolicy`, tự chép ra ngoài thư mục `OneDrive` nếu cần, đăng ký Sparse Package (`MyPartner.Desktop`) và khởi chạy **MyPartner**.

- Cài vào thư mục cố định: `.\install.cmd -InstallDir C:\Apps\MyPartner`
- Chạy chế độ Portable (không cần Developer Mode / Sparse Package): `.\install.cmd -Portable`

### Cài đặt thủ công (Từng bước)

> **Lưu ý thứ tự build:** Luôn chạy `npm --prefix src\MyPartner.UI run build` **trước** `dotnet build` để thư mục `ui-dist` được sao chép cùng `MyPartner.Host.exe`.

```powershell
git clone https://github.com/XZERO-0509/MyPartner.git
cd MyPartner

npm --prefix src\MyPartner.UI ci
npm --prefix src\MyPartner.UI run build
dotnet build src\MyPartner.Host\MyPartner.Host.csproj -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File .\packaging\Register-SparsePackage.ps1 -Configuration Release
```

Sau đó mở **Start Menu**, tìm **MyPartner** để chạy, và **nhấp đúp biểu tượng MyPartner ở System Tray** (góc dưới bên phải thanh tác vụ) để mở Cài đặt → **Ngôn ngữ → Tiếng Việt**.

### Chế độ Portable (Không cần Developer Mode)

```powershell
.\src\MyPartner.Host\bin\Release\net9.0-windows10.0.19041.0\MyPartner.Host.exe
```

*Lưu ý:* Ở chế độ chưa đóng gói, Windows giới hạn **Khởi động cùng Windows** và **Cầu nối thông báo**; mọi tính năng khác hoạt động bình thường, dữ liệu lưu tại `%LOCALAPPDATA%\MyPartner\`.

### Cách cập nhật

- **Cách nhanh nhất — Ngay trong MyPartner (Không cần tìm thư mục):**
  1. Nhấp đúp biểu tượng **MyPartner** ở **System Tray** → **Dữ liệu & Sao lưu** → nhấn **Cập nhật MyPartner** (hoặc **Mở thư mục cài đặt** để mở ngay `update.cmd`).
  2. Hoặc chuột phải biểu tượng **System Tray → Open Install Folder** → nhấp đúp **`update.cmd`**.
- **Qua Terminal (nếu cài bằng `git clone`):** Mở PowerShell trong thư mục `MyPartner` rồi chạy `.\update.cmd` (nếu cài ở thư mục riêng như `C:\Apps\MyPartner`, chạy `.\update.cmd -InstallDir C:\Apps\MyPartner`).
- **Nếu cài bằng file ZIP (không có Git):** Nhấn **Mở thư mục cài đặt**, tải bản ZIP mới nhất từ GitHub → giải nén đè → chạy `.\install.cmd`.
- **Dữ liệu cá nhân được bảo toàn:** Lịch trình, Ghi chú, Checklist, Cài đặt và cache lời bài hát lưu trong Windows AppData nên **không bị mất** khi cập nhật (mở nhanh qua **Mở thư mục dữ liệu**).

### Khắc phục sự cố & Gỡ cài đặt

- **Lỗi chặn script PowerShell (`ExecutionPolicy`):** Dùng `.\install.cmd` hoặc thêm `-NoProfile -ExecutionPolicy Bypass`.
- **Lỗi `0x80073CFF`:** Windows chưa bật **Developer Mode** (bật trong **Use developer features**) hoặc chạy `.\install.cmd -Portable`.
- **Lỗi thiếu `.NET 9 SDK`:** Kiểm tra bằng `dotnet --list-sdks` — cần bản **SDK 9.x**, không phải chỉ Runtime.
- **Cửa sổ trống trắng khi mở:** Do build `.NET` trước khi build React UI; hãy chạy lại `.\install.cmd`.
- **Thư mục mã nguồn nằm trong `OneDrive`:** Windows AppX hay từ chối đăng ký trong OneDrive; dùng `.\install.cmd` hoặc `-InstallDir C:\Apps\MyPartner`.
- **Gỡ cài đặt nhanh (1 lệnh):** Chạy từ thư mục repo để tự động dừng `MyPartner.Host`, hủy đăng ký Sparse Package và dọn `%LOCALAPPDATA%\MyPartnerApp` (nếu có):
  ```powershell
  .\uninstall.cmd
  # Thêm -RemoveData để xóa luôn dữ liệu cục bộ (%LOCALAPPDATA%\MyPartner)
  .\uninstall.cmd -RemoveData
  # Thêm -InstallDir nếu bạn dùng thư mục cài đặt tùy chọn
  .\uninstall.cmd -InstallDir C:\Apps\MyPartner
  ```
  _(Cách thủ công: chuột phải biểu tượng System Tray → **Quit**, rồi chạy `powershell -NoProfile -ExecutionPolicy Bypass -File .\packaging\Register-SparsePackage.ps1 -Unregister`)_.
