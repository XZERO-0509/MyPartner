# MyPartner

A non-intrusive, Apple-inspired **Dynamic Island & Personal Productivity Partner** for **Windows 10 (version 2004 / Build 19041+) and Windows 11**.

Built with **.NET 9 (WPF + Win32 + WebView2)** and **React + TypeScript + Tailwind CSS**, using local SQLite persistence and Windows DPAPI encryption.

> **Language / Bahasa / 言語:** [English (Main)](#english) · [Bahasa Indonesia](#bahasa-indonesia) · [日本語](#日本語)

---

<a id="english"></a>

## 🇬🇧 English (Main)

### Overview

**MyPartner** brings a floating pill or notch-style Dynamic Island to the top of your Windows desktop without stealing focus or blocking mouse clicks behind transparent regions (`SetWindowRgn` + `WS_EX_LAYERED` precision hit-testing).

### Key Features

- **Adaptive Dynamic Island (`Floating Pill` & `Notch-style`)**
  - Smooth spring animations (`Snappy`, `Balanced`, `Soft`) with customizable scale (`85%–130%`), top margin, and crisp rim contrast.
  - **Auto-Fade when Idle (Default ON):** Fades into a subtle translucent pill when idle (`5%–100%`, default `18%`), then reveals cleanly on hover or active events, plus overall **Island Opacity (`40%–100%`)**.
  - **Multi-Activity Split Bubble & Transient HUDs:** Displays simultaneous active tasks and temporary popups for volume, brightness, battery, Bluetooth, Caps Lock/mic mute, alarms, and notifications.
  - **Multi-Monitor & Fullscreen Auto-Hide:** Automatically hides over fullscreen games/videos while staying summonable via global hotkeys.
- **Spotify-Style Dynamic Media HUD & Synced Lyrics**
  - Connects to Windows **SMTC** (Spotify, browsers, media players) with Play/Pause, Next, Previous, Seek bar, album art, and dynamic blurred album-art background glow.
  - **Synced Lyrics (`.lrc`) & Offline Cache:** Displays real-time synced lyrics inside the Dynamic Island (with intro pulse dots and smooth active-line scrolling) using open LRCLIB lookup or local `.lrc` files, and caches lyrics locally in `%LOCALAPPDATA%\MyPartner\lyrics_cache\` for zero-network offline playback afterward.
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
  - Default shortcuts: `Ctrl+Alt+Space` (Expand), `Ctrl+Alt+H` (Show/Hide), `Ctrl+Alt+F` (Focus), `Ctrl+Alt+N` (Quick Note), `Ctrl+Alt+P` (Privacy Mode).
  - Full local JSON export/import backup in **Settings → Data & Backup**.

### Project Structure

```text
MyPartner/
├── docs/
│   ├── plans/                 # Implementation plans
│   └── specs/                 # Architecture & design specifications
├── packaging/
│   ├── Assets/                # Packaged Store/Start Menu PNG icons
│   ├── AppxManifest.xml       # Windows Sparse Package manifest
│   ├── New-DevCert.ps1        # Local development certificate helper
│   └── Register-SparsePackage.ps1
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
└── MyPartner.sln
```

### System Requirements

- **OS:** Windows 10 version 2004 (Build `19041`) or newer, or Windows 11 (x64)
- **.NET 9 SDK / Desktop Runtime** ([Microsoft .NET 9](https://dotnet.microsoft.com/download/dotnet/9.0))
- **Microsoft Edge WebView2 Evergreen Runtime** (pre-installed on modern Windows 10/11; otherwise install from [Microsoft WebView2](https://developer.microsoft.com/en-us/microsoft-edge/webview2/))
- **Node.js 20+ & npm** (for building the React/Vite UI from source)

### Installation Guide (Recommended: Full Features via Sparse Package)

Installing with a Windows **Sparse Package** (`MyPartner.Desktop`) registers the app in the **Start Menu** and enables **Launch on Startup** (`StartupTask`) and **Windows Notification Bridge** (`UserNotificationListener`).

#### Step 1 — Enable Windows Developer Mode
1. Press `Win + I` (or open **Windows Search** → search **Use developer features**).
2. Enable **Developer Mode** and confirm **Yes**.

#### Step 2 — Clone & Build from Source
Open **PowerShell** and run:

```powershell
git clone https://github.com/XZERO-0509/MyPartner.git
cd MyPartner

npm --prefix src\MyPartner.UI ci
npm --prefix src\MyPartner.UI run build
dotnet build MyPartner.sln -c Release
```

#### Step 3 — Register the Sparse Package
Choose either option:

- **Option A — Register directly from the build output folder:**
  ```powershell
  .\packaging\Register-SparsePackage.ps1 -Configuration Release
  ```
  *(Keep `src\MyPartner.Host\bin\Release\net9.0-windows10.0.19041.0` in place while registered here.)*

- **Option B — Install into a permanent folder (e.g. `C:\Apps\MyPartner`):**
  ```powershell
  New-Item -ItemType Directory -Path "C:\Apps\MyPartner" -Force | Out-Null
  Copy-Item -Path "src\MyPartner.Host\bin\Release\net9.0-windows10.0.19041.0\*" -Destination "C:\Apps\MyPartner" -Recurse -Force
  .\packaging\Register-SparsePackage.ps1 -ExternalLocation "C:\Apps\MyPartner"
  ```

> **Note on PowerShell ExecutionPolicy:** If `.ps1` script execution is blocked, run:
> ```powershell
> powershell -ExecutionPolicy Bypass -File .\packaging\Register-SparsePackage.ps1 -Configuration Release
> ```

#### Step 4 — Launch & Configure
1. Open the **Start Menu**, search for **MyPartner**, and launch it.
2. **Double-click** the **MyPartner** icon in the **System Tray** (bottom-right taskbar area) — or right-click → **Open Settings**.
3. Optionally enable **Launch on Startup** under **Behavior & Monitors**, and allow Windows notification access when prompted.

### Alternative: Portable / Unpackaged Mode (No Developer Mode Required)

Run the Release executable directly without registering a Sparse Package:

```powershell
.\src\MyPartner.Host\bin\Release\net9.0-windows10.0.19041.0\MyPartner.Host.exe
```

*Limitation in unpackaged mode:* Windows restricts `StartupTask` (Launch on Startup) and `UserNotificationListener` (Notification Bridge) to apps with Package Identity. All other modules work normally, storing local data under `%LOCALAPPDATA%\MyPartner\`.

### Updating & Troubleshooting

- **Error `0x80073CFF` when running `Register-SparsePackage.ps1`:** Ensure **Developer Mode** is turned **ON** in Windows Settings (**Use developer features**).
- **Start Menu icon shows a generic/gray icon after updating:** Restart Windows Explorer so Windows refreshes its icon cache:
  ```powershell
  Stop-Process -Name explorer -Force
  ```
- **Reinstalling / Updating cleanly:** Quit MyPartner from **System Tray → Quit**, pull/rebuild, then run:
  ```powershell
  .\packaging\Register-SparsePackage.ps1 -Unregister
  .\packaging\Register-SparsePackage.ps1 -Configuration Release
  ```

### Uninstall

1. Right-click the **MyPartner** icon in the System Tray → **Quit**.
2. Unregister the Sparse Package:
   ```powershell
   .\packaging\Register-SparsePackage.ps1 -Unregister
   ```
3. Delete `C:\Apps\MyPartner` (if using Option B) and optionally remove `%LOCALAPPDATA%\MyPartner\`.

---

<a id="bahasa-indonesia"></a>

## 🇮🇩 Bahasa Indonesia

### Ringkasan

**MyPartner** adalah aplikasi **Dynamic Island & Partner Produktivitas Personal** yang ringan dan non-intrusif untuk **Windows 10 (versi 2004 / Build 19041+) dan Windows 11**.

Dibangun menggunakan **.NET 9 (WPF + Win32 + WebView2)** dan **React + TypeScript + Tailwind CSS**, dengan penyimpanan lokal SQLite serta enkripsi Windows DPAPI.

### Fitur Utama

- **Dynamic Island Adaptif (`Floating Pill` & `Notch-style`)**
  - Animasi *spring* halus (`Snappy`, `Balanced`, `Soft`), pengaturan ukuran (`85%–130%`), jarak tepi atas, serta area klik presisi Win32 (`SetWindowRgn`) agar area transparan tidak pernah menghalangi klik aplikasi lain.
  - **Transparan Saat Idle (Default ON) & Pengaturan Opacity:** Otomatis meredup saat idle (`5%–100%`, default `18%`) dan muncul penuh saat kursor diarahkan ke atas; tersedia juga slider **Island Opacity (`40%–100%`)**.
  - **Split Bubble & Transient HUD:** Menampilkan 2 aktivitas sekaligus serta popup cepat untuk volume, kecerahan layar, baterai, Bluetooth, Caps Lock/Mic Mute, alarm, dan notifikasi.
  - **Multi-Monitor & Auto-Hide Fullscreen:** Otomatis bersembunyi saat game atau video layar penuh, tetap bisa dipanggil lewat hotkey.
- **Media HUD ala Spotify & Lirik Tersinkronisasi**
  - Terhubung ke **Windows SMTC** (Spotify, browser, media player) dengan tombol Play/Pause, Next, Previous, seek bar, cover album, dan **background dinamis blur berwarna sesuai album art yang sedang diputar**.
  - **Lirik Tersinkronisasi (`.lrc`) & Cache Offline:** Menampilkan lirik berjalan real-time (lengkap dengan titik animasi intro dan scroll otomatis) melalui LRCLIB atau file `.lrc` lokal, lalu disimpan lokal di `%LOCALAPPDATA%\MyPartner\lyrics_cache\` agar putaran berikutnya berjalan offline.
- **Fokus, Pomodoro, Timer & Kesehatan (`Focus`)**
  - Timer Pomodoro dengan statistik sesi dan opsi jeda media otomatis, timer hitung mundur paralel, stopwatch, alarm (*Snooze* / *Dismiss*), serta pengingat minum air, istirahat mata, dan peregangan.
- **Agenda & Kalender Offline (`Agenda`)**
  - Kelola jadwal harian dan impor file kalender `.ics` secara offline (mendukung jadwal berulang `RRULE`).
- **Catatan Cepat (`Notes`) & Checklist**
  - Catatan Markdown lokal terenkripsi dengan fitur *pin* dan daftar tugas harian.
- **File Shelf & Clipboard History (`Shelf`)**
  - Tarik & lepas (*drag & drop*) file ke pill Dynamic Island untuk ditampung sementara, lalu seret ke aplikasi lain atau buka di Explorer.
  - Riwayat clipboard teks dan gambar terenkripsi dengan fitur Pin dan hapus otomatis saat layar dikunci.
- **Kontrol Sistem & Indikator Privasi (`System` & `Privacy & Security`)**
  - Kontrol Volume/Mute, kecerahan layar (WMI / DDC/CI), pantauan CPU/RAM/Baterai/Jaringan, indikator real-time Kamera/Mikrofon aktif, serta **Notification Bridge** lengkap dengan **Privacy Mode** dan **Do Not Disturb**.
- **Global Hotkey, System Tray & Backup**
  - Shortcut bawaan: `Ctrl+Alt+Space` (Buka/Tutup), `Ctrl+Alt+H` (Sembunyikan/Tampilkan), `Ctrl+Alt+F` (Tab Fokus), `Ctrl+Alt+N` (Catatan Cepat), `Ctrl+Alt+P` (Privacy Mode).
  - Export dan Import seluruh data via JSON di **Settings → Data & Backup**.

### Kebutuhan Sistem

- **OS:** Windows 10 versi 2004 (Build `19041`) ke atas, atau Windows 11 (x64)
- **.NET 9 SDK / Desktop Runtime**
- **Microsoft Edge WebView2 Evergreen Runtime** (umumnya sudah terpasang di Windows 10/11 modern)
- **Node.js 20+ & npm** (jika build UI dari source code)

### Panduan Instalasi Lengkap (Direkomendasikan: Fitur Penuh via Sparse Package)

Metode ini mendaftarkan **MyPartner** ke **Start Menu** dan mengaktifkan **Launch on Startup** serta **Windows Notification Bridge**.

#### Langkah 1 — Aktifkan Developer Mode di Windows
1. Buka **Settings Windows** (`Win + I`) atau cari **Use developer features** di kotak pencarian Windows.
2. Nyalakan toggle **Developer Mode** dan klik **Yes**.

#### Langkah 2 — Clone & Build Project
Buka **PowerShell**, lalu jalankan:

```powershell
git clone https://github.com/XZERO-0509/MyPartner.git
cd MyPartner

npm --prefix src\MyPartner.UI ci
npm --prefix src\MyPartner.UI run build
dotnet build MyPartner.sln -c Release
```

#### Langkah 3 — Daftarkan Aplikasi (Pilih Salah Satu)
- **Opsi A — Langsung dari folder build:**
  ```powershell
  .\packaging\Register-SparsePackage.ps1 -Configuration Release
  ```
  *(Jangan hapus folder `src\MyPartner.Host\bin\Release\net9.0-windows10.0.19041.0` selama terdaftar di sini.)*

- **Opsi B — Pasang di folder permanen (misal `C:\Apps\MyPartner`):**
  ```powershell
  New-Item -ItemType Directory -Path "C:\Apps\MyPartner" -Force | Out-Null
  Copy-Item -Path "src\MyPartner.Host\bin\Release\net9.0-windows10.0.19041.0\*" -Destination "C:\Apps\MyPartner" -Recurse -Force
  .\packaging\Register-SparsePackage.ps1 -ExternalLocation "C:\Apps\MyPartner"
  ```

> **Jika PowerShell memblokir skrip `.ps1` (ExecutionPolicy):**
> ```powershell
> powershell -ExecutionPolicy Bypass -File .\packaging\Register-SparsePackage.ps1 -Configuration Release
> ```

#### Langkah 4 — Jalankan & Atur
1. Buka **Start Menu**, cari **MyPartner**, lalu jalankan.
2. **Klik ganda ikon MyPartner di System Tray** (pojok kanan bawah taskbar sebelah jam/Wi-Fi) atau klik kanan → **Open Settings**.
3. Aktifkan **Launch on Startup** di **Behavior & Monitors** jika ingin menyala otomatis saat Windows booting.

### Mode Alternatif: Tanpa Install (Portable / Unpackaged)

Jalankan file `.exe` langsung tanpa mengaktifkan Developer Mode:

```powershell
.\src\MyPartner.Host\bin\Release\net9.0-windows10.0.19041.0\MyPartner.Host.exe
```

*Catatan:* Pada mode ini fitur **Launch on Startup** dan **Windows Notification Bridge** tidak aktif karena batasan identitas paket Windows. Fitur lainnya tetap berjalan penuh.

### Pemecahan Masalah & Cara Uninstall

- **Error `0x80073CFF`:** Pastikan **Developer Mode** di menu **Use developer features** sudah menyala.
- **Ikon Start Menu/Taskbar masih terlihat abu-abu setelah update:** Restart Windows Explorer untuk membersihkan cache ikon:
  ```powershell
  Stop-Process -Name explorer -Force
  ```
- **Uninstall:** Tutup MyPartner lewat **klik kanan ikon System Tray → Quit**, lalu jalankan:
  ```powershell
  .\packaging\Register-SparsePackage.ps1 -Unregister
  ```
  *(Hapus juga `C:\Apps\MyPartner` jika memakai Opsi B, dan `%LOCALAPPDATA%\MyPartner\` jika ingin menghapus seluruh data lokal.)*

---

<a id="日本語"></a>

## 🇯🇵 日本語 (Japanese)

### 概要

**MyPartner** は、**Windows 10（バージョン 2004 / ビルド 19041 以降）および Windows 11** 向けに設計された、邪魔にならない Apple スタイルの **Dynamic Island ＆ パーソナル生産性パートナー** デスクトップアプリです。

**.NET 9（WPF + Win32 + WebView2）** と **React + TypeScript + Tailwind CSS** で構築され、ローカル SQLite と Windows DPAPI 暗号化を採用しています。

### 主な機能

- **アダプティブ Dynamic Island（`Floating Pill` / `Notch-style`）**
  - スプリング物理アニメーション（`Snappy` / `Balanced` / `Soft`）、サイズ調整（`85%〜130%`）、余白調整に対応し、`SetWindowRgn` による精密なクリック透過で背後のアプリ操作を妨げません。
  - **アイドル時の自動透過（デフォルト ON）＆ 不透明度設定：** アイドル時は半透明（`5%〜100%`、既定 `18%`）にフェードし、カーソルを合わせると滑らかに表示されます。通常の **Island Opacity（`40%〜100%`）** も調整可能です。
  - **マルチアクティビティ分割表示 ＆ 一時 HUD：** 音量、輝度、バッテリー、Bluetooth、Caps Lock / マイクミュート、アラーム、通知を即座に表示します。
  - **マルチモニター ＆ フルスクリーン自動非表示：** ゲームや動画の全画面再生中は自動で隠れ、ホットキーで呼び出せます。
- **Spotify 風ダイナミック背景 ＆ 同期歌詞表示**
  - Windows **SMTC**（Spotify、ブラウザ等）と連携し、再生/一時停止、曲送り/戻し、シークバー、アルバムアートに合わせたブラー＋カラーグラデーション背景を表示します。
  - **同期歌詞（`.lrc`）＆ オフラインキャッシュ：** LRCLIB またはローカル `.lrc` ファイルからタイムスタンプ付き歌詞を取得してリアルタイム表示（イントロドット＆自動スクロール対応）し、`%LOCALAPPDATA%\MyPartner\lyrics_cache\` に保存して次回以降は完全オフラインで表示します。
- **集中タイマー・アラーム・健康リマインダー（`Focus`）**
  - ポモドーロタイマー、複数カウントダウン、ラップ付きストップウォッチ、繰り返しアラーム（スヌーズ/解除）、水分補給・目の休憩・ストレッチ通知を搭載。
- **オフラインカレンダー ＆ `.ics` インポート（`Agenda`）**
  - ローカル予定管理および `.ics` ファイル（`RRULE` 繰り返し対応）のオフライン取り込み。
- **クイックノート（`Notes`）＆ チェックリスト**
  - ローカル暗号化された Markdown メモとタスクリスト。
- **ファイルシェルフ ＆ クリップボード履歴（`Shelf`）**
  - 画面上部のピルへファイルをドラッグ＆ドロップして一時保管し、他アプリへのドラッグアウトやエクスプローラー表示が可能。
  - 暗号化されたテキスト・画像クリップボード履歴とピン留め機能。
- **システム制御 ＆ プライバシー表示（`System` / `Privacy & Security`）**
  - 音量・明るさ（WMI / DDC/CI）調整、CPU / RAM / バッテリー / 通信速度監視、カメラ・マイク使用インジケーター、**Windows 通知ブリッジ**（プライバシーモード / おやすみモード対応）。
- **グローバルホットキー、トレイメニュー、バックアップ**
  - 既定キー：`Ctrl+Alt+Space`（開閉）、`Ctrl+Alt+H`（表示切替）、`Ctrl+Alt+F`（Focus）、`Ctrl+Alt+N`（クイックメモ）、`Ctrl+Alt+P`（プライバシーモード）。設定から JSON バックアップの書き出し／復元が可能です。

### 動作環境

- **OS：** Windows 10 バージョン 2004（Build `19041`）以降、または Windows 11（x64）
- **.NET 9 SDK / Desktop Runtime**
- **Microsoft Edge WebView2 Evergreen ランタイム**（通常の Windows 10/11 には標準搭載）
- **Node.js 20+ ＆ npm**（ソースからビルドする場合）

### インストール手順（推奨：Sparse Package によるフル機能構成）

Sparse Package（`MyPartner.Desktop`）として登録すると、**スタートメニューへの追加**、**Windows 起動時の自動起動**（`StartupTask`）、および **Windows 通知ブリッジ**（`UserNotificationListener`）が有効になります。

#### 手順 1 — Windows 開発者モードを有効化
1. `Win + I` で設定を開くか、Windows 検索で **Use developer features（開発者向け機能を使う）** を開きます。
2. **開発者モード（Developer Mode）** をオンにし、確認画面で **はい** をクリックします。

#### 手順 2 — クローンとビルド
**PowerShell** を開いて以下を実行します：

```powershell
git clone https://github.com/XZERO-0509/MyPartner.git
cd MyPartner

npm --prefix src\MyPartner.UI ci
npm --prefix src\MyPartner.UI run build
dotnet build MyPartner.sln -c Release
```

#### 手順 3 — パッケージ登録（いずれかを選択）
- **方法 A — ビルド出力フォルダから直接登録：**
  ```powershell
  .\packaging\Register-SparsePackage.ps1 -Configuration Release
  ```
  *（登録中は `src\MyPartner.Host\bin\Release\net9.0-windows10.0.19041.0` を削除しないでください。）*

- **方法 B — 固定フォルダ（例：`C:\Apps\MyPartner`）へ配置して登録：**
  ```powershell
  New-Item -ItemType Directory -Path "C:\Apps\MyPartner" -Force | Out-Null
  Copy-Item -Path "src\MyPartner.Host\bin\Release\net9.0-windows10.0.19041.0\*" -Destination "C:\Apps\MyPartner" -Recurse -Force
  .\packaging\Register-SparsePackage.ps1 -ExternalLocation "C:\Apps\MyPartner"
  ```

> **PowerShell の ExecutionPolicy でブロックされる場合：**
> ```powershell
> powershell -ExecutionPolicy Bypass -File .\packaging\Register-SparsePackage.ps1 -Configuration Release
> ```

#### 手順 4 — 起動と初期設定
1. **スタートメニュー**から **MyPartner** を検索して起動します。
2. タスクバー右下の **システムトレイアイコン** をダブルクリック（または右クリック → **Open Settings**）して設定を開きます。
3. 必要に応じて **Behavior & Monitors** から **Launch on Startup** を有効にしてください。

### 代替方法：ポータブル実行（開発者モード不要）

Sparse Package を登録せずに `.exe` を直接起動することもできます：

```powershell
.\src\MyPartner.Host\bin\Release\net9.0-windows10.0.19041.0\MyPartner.Host.exe
```

*注意：* 未パッケージ実行時は Windows の仕様により **自動起動** と **通知ブリッジ** が無効になりますが、その他の機能はすべて利用できます。

### トラブルシューティング ＆ アンインストール

- **`0x80073CFF` エラーが出る場合：** Windows の **開発者モード** がオンになっているか確認してください。
- **更新後にアイコンが古いまま表示される場合：** エクスプローラーを再起動してアイコンキャッシュを更新します：
  ```powershell
  Stop-Process -Name explorer -Force
  ```
- **アンインストール：** システムトレイアイコンを右クリック → **Quit** で終了後、以下を実行してください：
  ```powershell
  .\packaging\Register-SparsePackage.ps1 -Unregister
  ```
  *（方法 B を使った場合は `C:\Apps\MyPartner`、データも削除する場合は `%LOCALAPPDATA%\MyPartner\` を削除してください。）*
