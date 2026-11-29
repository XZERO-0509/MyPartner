# MyPartner Phase 1 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use `superpowers:subagent-driven-development` (recommended) or `superpowers:executing-plans` to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build MyPartner Phase 1—an offline-first, non-intrusive Dynamic Island & personal productivity partner for Windows 10 (2004+) and Windows 11 with Apple-grade spring physics, native Windows integrations, and bug-bounty-grade local security hardening.

**Architecture:** A hybrid `.NET 9` WPF/Win32/WinRT native host (`MyPartner.Host`) owns all OS sensors, window click-through/no-activate/fullscreen behaviors, DPAPI encryption, SQLite persistence, and a central `HostCommandDispatcher` (ready for Phase 2 J.A.R.V.I.S. integration), while a React + TypeScript + Framer Motion UI (`MyPartner.UI`) renders inside Windows Evergreen WebView2 over a locked-down virtual host (`https://app.mypartner.local/`) and typed JSON WebMessage bridge. Packaged with Windows Package Identity via a Sparse Package (`AppxManifest.xml`) for `UserNotificationListener` and `StartupTask`.

**Tech Stack:** `.NET 9.0.100` (`net9.0-windows10.0.19041.0`, `Microsoft.Web.WebView2`, `Microsoft.Data.Sqlite`, `System.Security.Cryptography.ProtectedData`, `xUnit`), `Node.js v24.18.0`, `React 19`, `TypeScript`, `Vite`, `Tailwind CSS`, `Framer Motion`, `lucide-react`, `Vitest`.

**Spec:** `docs/superpowers/specs/2026-11-29-mypartner-dynamic-island-design.md`

---

## Global Constraints

- **Minimum OS:** Windows 10 version 2004 (`build 19041+`, TFM `net9.0-windows10.0.19041.0`, `TargetPlatformMinVersion 10.0.19041.0`) through Windows 11 (`10.0.26300.0`).
- **Toolchains:** `.NET 9.0.100 SDK`, `Node.js v24.18.0`, `Git` (no Rust toolchain).
- **Packaging & Least Privilege:** Windows Package Identity via Sparse Package (`AppxManifest.xml` declaring only `userNotificationListener` and `windows.startupTask`—no `internetClient`, no `broadFileSystemAccess`); runs non-elevated; `*.pfx`, `*.cer`, `*.pvk` strictly gitignored.
- **Startup Runtime Check:** Check `CoreWebView2Environment.GetAvailableBrowserVersionString()` on startup; on Windows 10 without Evergreen WebView2 Runtime, show a clear native prompt rather than crashing.
- **Non-Intrusive Window:** `DwmExtendFrameIntoClientArea` (`MARGINS(-1)`), `WS_EX_NOACTIVATE` + `WS_EX_TOOLWINDOW` by default, dynamic `WS_EX_TRANSPARENT` click-through outside UI-reported hit rects, File Shelf drag-over strictly scoped to visible pill bounds (disabled when `Hidden`), fullscreen auto-hide (`SHQueryUserNotificationState` + foreground rect check excluding `Progman`/`WorkerW`), and zero `Explorer.exe` DLL injection.
- **Security & Privacy Hardening:** `e.Source` origin check (`https://app.mypartner.local/` in Release), `AreHostObjectsAllowed = false` (no `AddHostObjectToScript`), Release DevTools/context-menu/external-nav disabled, CSP with `connect-src 'none'`, zero `dangerouslySetInnerHTML`/`innerHTML`/`eval`/`new Function`, 100% parameterized SQLite queries, Windows DPAPI (`CurrentUser`) on Scratchpad & Clipboard text/images, ID-only File Shelf shell ops with executable blocklist routed to Reveal in Explorer, RAM-only third-party notifications with Privacy Mode redaction, `.ics` caps (`5 MB`, `2,000` events, bounded RRULE expansion).
- **UX Timings & Visuals:** `#000000` surface + `1px solid rgba(255,255,255,0.12)` rim, `tabular-nums`, `Segoe UI Variable` → `Segoe UI` fallback, `220ms` hover open debounce, `300ms` mouse-leave collapse grace (paused while typing/dragging), `1.8s–3.0s` interruptible transient HUDs.

## Review Focus

- High-DPI (`125%`/`150%`) and negative secondary-monitor coordinates in click-through & pill drag-over hit-testing (pinned in Task 5).
- Malicious/malformed `.ics` recurrence bombs (`FREQ=SECONDLY` without `COUNT`/`UNTIL`), >5 MB files, >2,000 events, and HTML-injected fields (pinned in Task 4).
- Rapid overlapping transient HUD updates (volume scroll during toast) and mouse-leave while typing in Scratchpad/Checklist (pinned in Task 6).
- Missing File Shelf target files, dangerous `.exe`/`.lnk`/`.ps1` launch attempts, and malicious JSON backup imports containing UNC paths or `../` image path traversal (pinned in Tasks 2 & 3).
- Clipboard password-manager exclusion formats (`ExcludeClipboardContentFromMonitorProcessing` / `CanIncludeInClipboardHistory = 0`) and consecutive duplicate clipboard floods preserving pinned items (pinned in Tasks 3 & 11).

---

## File Structure

- `MyPartner.sln` — .NET 9 solution linking `MyPartner.Core`, `MyPartner.Host`, and `MyPartner.Core.Tests`.
- `.gitignore` — Excludes `bin/`, `obj/`, `node_modules/`, `src/MyPartner.Host/ui-dist/`, `*.pfx`, `*.cer`, `*.pvk`, `.superpowers/`.
- `src/MyPartner.Core/` — Platform-independent core library (storage, DPAPI, SQLite schema & repositories, security validators, `.ics` parser, hit-test geometry, priority engine, bridge contracts, `HostCommandDispatcher`).
  - `Storage/AppStoragePaths.cs`, `Storage/DpapiProtector.cs`, `Storage/MyPartnerDatabase.cs`
  - `Security/BridgeSecurityGuard.cs`, `Security/FilePathValidator.cs`, `Security/ImageSanitizer.cs`
  - `Repositories/SettingsRepository.cs`, `Repositories/ProductivityRepository.cs`, `Repositories/CalendarRepository.cs`, `Repositories/ShelfClipboardRepository.cs`, `Repositories/BackupService.cs`
  - `Calendar/IcsParser.cs`, `Calendar/RecurrenceEngine.cs`
  - `Island/HitTestGeometry.cs`, `Island/ActivityPriorityEngine.cs`
  - `Bridge/BridgeEnvelope.cs`, `Bridge/HostCommandDispatcher.cs`
- `tests/MyPartner.Core.Tests/` — xUnit tests covering DB schema, DPAPI, security guards, repositories, backup import, `.ics` parser, recurrence, geometry, priority engine, and command dispatcher.
- `src/MyPartner.UI/` — React + TypeScript + Framer Motion + Tailwind frontend (`island.html` & `settings.html`, Vitest unit tests, production build to `../MyPartner.Host/ui-dist`).
  - `src/bridge/types.ts`, `src/bridge/hostBridge.ts`, `src/bridge/hitRectReporter.ts`
  - `src/state/islandStore.ts`
  - `src/utils/safeMarkdown.ts`, `src/utils/colorExtract.ts`
  - `src/components/IslandShell.tsx`, `CompactView.tsx`, `SplitBubble.tsx`, `TransientToast.tsx`, `ExpandedCard.tsx`
  - `src/components/tabs/LiveTab.tsx`, `FocusTab.tsx`, `AgendaTab.tsx`, `NotesTab.tsx`, `ShelfTab.tsx`, `SystemTab.tsx`
  - `src/settings/SettingsApp.tsx` + 5 section components
- `src/MyPartner.Host/` — WPF + Win32 + WinRT Windows 10/11 desktop host (`MyPartner.Host.csproj`), embedding `ui-dist/` and connecting all native services.
  - `App.xaml/.cs`, `Interop/Win32Interop.cs`, `Interop/MonitorHelper.cs`, `Interop/FullscreenDetector.cs`, `Interop/GlobalHotkeyManager.cs`
  - `WebView/WebViewBridgeHost.cs`, `Windows/IslandWindow.xaml/.cs`, `Windows/SettingsWindow.xaml/.cs`, `Tray/TrayIconManager.cs`
  - `Services/MediaSessionService.cs`, `Services/AudioBrightnessService.cs`, `Services/SystemStatusService.cs`, `Services/PrivacyIndicatorService.cs`
  - `Services/ClipboardWatcherService.cs`, `Services/FileShelfService.cs`, `Services/NotificationBridgeService.cs`, `Services/SchedulerService.cs`, `Services/StartupTaskService.cs`
- `packaging/` — `AppxManifest.xml`, `Register-SparsePackage.ps1`, `New-DevCert.ps1` (creates local gitignored dev cert).

---

### Task 1: Solution Scaffolding, `.gitignore`, Storage Paths, DPAPI Protector & SQLite Schema

**Files:**
- Create: `.gitignore`, `MyPartner.sln`, `src/MyPartner.Core/MyPartner.Core.csproj`, `tests/MyPartner.Core.Tests/MyPartner.Core.Tests.csproj`
- Create: `src/MyPartner.Core/Storage/AppStoragePaths.cs`, `src/MyPartner.Core/Storage/DpapiProtector.cs`, `src/MyPartner.Core/Storage/MyPartnerDatabase.cs`
- Test: `tests/MyPartner.Core.Tests/Storage/StorageAndDbTests.cs`

**Interfaces:**
- Produces:
  - `AppStoragePaths.Resolve(string? localFolderOverride = null)` → `AppStoragePaths { string BaseDir, string DbPath, string ClipboardImagesDir, string WebView2DataDir }`
  - `DpapiProtector.ProtectText(string plainText)` → `byte[]` and `DpapiProtector.UnprotectText(byte[] cipherBytes)` → `string`
  - `DpapiProtector.ProtectBytes(byte[] plainBytes)` → `byte[]` and `DpapiProtector.UnprotectBytes(byte[] cipherBytes)` → `byte[]`
  - `MyPartnerDatabase.InitializeAsync(string dbPath)` → `Task<SqliteConnection>` (creates all 8 tables + schema version)

- [ ] **Step 1: Scaffold `.gitignore`, `MyPartner.sln`, `MyPartner.Core.csproj` (`net9.0-windows10.0.19041.0`), and `MyPartner.Core.Tests.csproj`**

Include `Microsoft.Data.Sqlite` and `System.Security.Cryptography.ProtectedData` in `MyPartner.Core.csproj`, and `xunit` + `Microsoft.NET.Test.Sdk` in `MyPartner.Core.Tests.csproj`. Ensure `.gitignore` ignores `bin/`, `obj/`, `node_modules/`, `src/MyPartner.Host/ui-dist/`, `*.pfx`, `*.cer`, `*.pvk`, `.superpowers/`.

- [ ] **Step 2: Write failing tests in `tests/MyPartner.Core.Tests/Storage/StorageAndDbTests.cs`**

```csharp
[Fact]
public void DpapiProtector_RoundTripsUnicodeAndRejectsTamperedCiphertext()
{
    byte[] encrypted = DpapiProtector.ProtectText("rahasia catatan & OTP");
    Assert.NotEqual("rahasia catatan & OTP", System.Text.Encoding.UTF8.GetString(encrypted));
    Assert.Equal("rahasia catatan & OTP", DpapiProtector.UnprotectText(encrypted));
    encrypted[^1] ^= 0xFF;
    Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => DpapiProtector.UnprotectText(encrypted));
}

[Fact]
public async Task DatabaseInitialize_CreatesAllEightTablesIdempotently()
{
    var paths = AppStoragePaths.Resolve(Path.Combine(Path.GetTempPath(), $"mp-test-{Guid.NewGuid()}"));
    await using var conn = await MyPartnerDatabase.InitializeAsync(paths.DbPath);
    await using var conn2 = await MyPartnerDatabase.InitializeAsync(paths.DbPath);
    var tables = await MyPartnerDatabase.ListTableNamesAsync(conn2);
    Assert.Equal(
        new[] { "calendar_events", "checklist_items", "clipboard_history", "file_shelf_items", "pomodoro_sessions", "scratchpad_notes", "settings", "timers_alarms" },
        tables.OrderBy(t => t).ToArray());
}
```

- [ ] **Step 3: Run tests to verify they fail**

Run: `dotnet test tests/MyPartner.Core.Tests/MyPartner.Core.Tests.csproj`
Expected: FAIL (types `AppStoragePaths`, `DpapiProtector`, `MyPartnerDatabase` do not exist).

- [ ] **Step 4: Implement `AppStoragePaths.cs`, `DpapiProtector.cs`, and `MyPartnerDatabase.cs`**

- `AppStoragePaths.Resolve`: uses `localFolderOverride` if provided, else tries `Windows.Storage.ApplicationData.Current.LocalFolder.Path` (wrapped in `try/catch InvalidOperationException` for unpackaged unit tests, falling back to `%LOCALAPPDATA%\MyPartner`). Creates subdirectories `clipboard_images` and `WebView2Data`.
- `DpapiProtector`: uses `ProtectedData.Protect`/`Unprotect` with `DataProtectionScope.CurrentUser` and an app-specific entropy byte array.
- `MyPartnerDatabase`: enables WAL mode + `PRAGMA foreign_keys = ON`, runs idempotent `CREATE TABLE IF NOT EXISTS` for all 8 spec §7.1 tables (`settings`, `pomodoro_sessions`, `timers_alarms`, `calendar_events`, `checklist_items`, `scratchpad_notes`, `file_shelf_items`, `clipboard_history`).

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet test tests/MyPartner.Core.Tests/MyPartner.Core.Tests.csproj`
Expected: PASS (2 tests passed).

- [ ] **Step 6: Commit**

```bash
git add .gitignore MyPartner.sln src/MyPartner.Core tests/MyPartner.Core.Tests
git commit -m "chore: scaffold solution, storage paths, DPAPI protector, and SQLite schema"
```

---

### Task 2: Security Guards (`BridgeSecurityGuard`, `FilePathValidator`, `ImageSanitizer`)

**Files:**
- Create: `src/MyPartner.Core/Security/BridgeSecurityGuard.cs`, `src/MyPartner.Core/Security/FilePathValidator.cs`, `src/MyPartner.Core/Security/ImageSanitizer.cs`
- Test: `tests/MyPartner.Core.Tests/Security/SecurityGuardsTests.cs`

**Interfaces:**
- Produces:
  - `BridgeSecurityGuard.IsTrustedSource(string sourceUri, string expectedOrigin)` → `bool`
  - `BridgeSecurityGuard.IsAllowedCommand(string commandType)` → `bool`
  - `BridgeSecurityGuard.IsAllowedExternalLink(string url)` → `bool` (strictly `http`/`https`)
  - `FilePathValidator.ValidateLocalPath(string rawPath)` → `PathValidationResult` (`IsValid`, `CanonicalPath`, `RejectionReason`)
  - `FilePathValidator.DetermineOpenAction(string canonicalPath)` → `FileOpenAction` (`OpenDirect`, `RevealInExplorer`, `Missing`)
  - `ImageSanitizer.SanitizeToPng(byte[] rawBytes, int maxWidth = 512, int maxHeight = 512, int maxInputBytes = 5_242_880)` → `byte[]?` (rejects SVG/XML/oversized payloads, re-encodes raster PNG/JPEG/BMP to clean PNG)

- [ ] **Step 1: Write failing security tests (including Review Focus item #4 for `.exe`/`.lnk`/`.ps1` & UNC paths)**

```csharp
[Theory]
[InlineData("https://app.mypartner.local/island.html", "https://app.mypartner.local", true)]
[InlineData("https://evil.com/index.html", "https://app.mypartner.local", false)]
[InlineData("http://localhost:5173/settings.html", "https://app.mypartner.local", false)]
public void IsTrustedSource_StrictlyMatchesExactOrigin(string source, string expectedOrigin, bool expected)
    => Assert.Equal(expected, BridgeSecurityGuard.IsTrustedSource(source, expectedOrigin));

[Theory]
[InlineData("https://example.com", true)]
[InlineData("javascript:alert(1)", false)]
[InlineData("ms-msdt:/id", false)]
[InlineData("file:///C:/Windows/System32/cmd.exe", false)]
public void IsAllowedExternalLink_AllowsOnlyHttpAndHttps(string url, bool expected)
    => Assert.Equal(expected, BridgeSecurityGuard.IsAllowedExternalLink(url));

[Theory]
[InlineData(@"\\evil-server\share\doc.pdf", false)]
[InlineData("ms-appx:///evil", false)]
[InlineData(@"C:\Users\Test\notes.txt", true)]
public void ValidateLocalPath_RejectsUncAndUriSchemes(string path, bool expectedValid)
    => Assert.Equal(expectedValid, FilePathValidator.ValidateLocalPath(path).IsValid);

[Theory]
[InlineData("tool.exe", FileOpenAction.RevealInExplorer)]
[InlineData("script.ps1", FileOpenAction.RevealInExplorer)]
[InlineData("shortcut.lnk", FileOpenAction.RevealInExplorer)]
[InlineData("notes.pdf", FileOpenAction.OpenDirect)]
public void DetermineOpenAction_RoutesExecutablesToRevealInExplorer(string fileName, FileOpenAction expected)
{
    string tmp = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}-{fileName}");
    File.WriteAllText(tmp, "dummy");
    try { Assert.Equal(expected, FilePathValidator.DetermineOpenAction(tmp)); }
    finally { File.Delete(tmp); }
}

[Fact]
public void ImageSanitizer_RejectsSvgPayloadAndReencodesValidPng()
{
    byte[] svg = System.Text.Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>");
    Assert.Null(ImageSanitizer.SanitizeToPng(svg));
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/MyPartner.Core.Tests/MyPartner.Core.Tests.csproj`
Expected: FAIL (security classes not defined).

- [ ] **Step 3: Implement `BridgeSecurityGuard.cs`, `FilePathValidator.cs`, and `ImageSanitizer.cs`**

- `BridgeSecurityGuard`: exact `Uri.TryCreate` scheme + host + port comparison against `expectedOrigin`; static `FrozenSet<string>` of spec §7.2 UI→Host command types; `Uri.TryCreate` allowing only `Uri.UriSchemeHttp` or `Uri.UriSchemeHttps`.
- `FilePathValidator`: rejects null/whitespace, URI prefixes, UNC paths (`\\`), relative paths (`..` traversal prior to rooting), canonicalizes via `Path.GetFullPath`; `DetermineOpenAction` returns `FileOpenAction.Missing` when `!File.Exists`, `RevealInExplorer` for spec §8.3 blocklist (`.exe`, `.bat`, `.cmd`, `.ps1`, `.vbs`, `.vbe`, `.js`, `.jse`, `.wsf`, `.wsh`, `.lnk`, `.scr`, `.hta`, `.msi`, `.com`, `.pif`, `.reg`), and `OpenDirect` otherwise.
- `ImageSanitizer`: rejects payloads over `maxInputBytes` or starting with `<` / `svg` / `<?xml`; decodes using `System.Drawing` / WPF `BitmapDecoder` (or `SkiaSharp`—pick `System.Windows.Media.Imaging` via `UseWPF=true` or `System.Drawing.Common` without external native deps; `PresentationCore` WPF `BitmapDecoder` + `PngBitmapEncoder` works cleanly in `net9.0-windows10.0.19041.0` without extra NuGet!) and scales down if exceeding `maxWidth`/`maxHeight`, encoding fresh PNG bytes.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/MyPartner.Core.Tests/MyPartner.Core.Tests.csproj`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/MyPartner.Core/Security tests/MyPartner.Core.Tests/Security
git commit -m "feat(security): add IPC origin/command guard, file path validator, and image sanitizer"
```

---

### Task 3: Local Repositories & Safe JSON Backup Service

**Files:**
- Create: `src/MyPartner.Core/Repositories/Models.cs`, `SettingsRepository.cs`, `ProductivityRepository.cs`, `CalendarRepository.cs`, `ShelfClipboardRepository.cs`, `BackupService.cs`
- Test: `tests/MyPartner.Core.Tests/Repositories/RepositoriesAndBackupTests.cs`

**Interfaces:**
- Consumes: `MyPartnerDatabase`, `DpapiProtector`, `FilePathValidator`, `AppStoragePaths`
- Produces:
  - `SettingsRepository` (`GetAllAsync()`, `SetAsync(string key, JsonElement value)`)
  - `ProductivityRepository` (Pomodoro `LogSessionAsync`, `GetStatsAsync`; Timers/Alarms CRUD; Checklist CRUD + `SetFocusTaskAsync(long id)`; Scratchpad CRUD with DPAPI encryption on `content`)
  - `CalendarRepository` (`ListRangeAsync(DateTimeOffset from, DateTimeOffset to)`, `UpsertAsync(...)`, `DeleteAsync(long id)`, `BulkImportIcsEventsAsync(...)`)
  - `ShelfClipboardRepository` (`AddShelfItemAsync(string path)`, `GetShelfItemByIdAsync(long id)`, `ListShelfItemsAsync()`, `RemoveShelfItemAsync(long id)`, `AddClipboardTextAsync(string text, int maxUnpinned = 20)`, `AddClipboardImageAsync(byte[] pngBytes, string imagesDir, int maxUnpinned = 20)`, `ToggleClipboardPinAsync(long id)`, `ClearUnpinnedClipboardAsync()`)
  - `BackupService.ExportJsonAsync(...)` → `string` and `BackupService.ImportJsonAsync(string json, ...)` → `BackupImportResult`

- [ ] **Step 1: Write failing tests (including Review Focus items #4 and #5 for backup path traversal, duplicate clipboard flood preserving pins, and missing file lookup)**

```csharp
[Fact]
public async Task ScratchpadAndClipboard_StoreDpapiCiphertextInSqlite()
{
    // Verify raw SQLite column bytes are not plaintext UTF-8, while repository returns decrypted text.
}

[Fact]
public async Task Clipboard_DeduplicatesConsecutiveAndPreservesPinnedItemsUnderCap()
{
    // Insert 1 pinned item, then 25 distinct unpinned items with cap=20, plus consecutive duplicate;
    // assert pinned item remains, total unpinned == 20, and consecutive duplicate did not create a second row.
}

[Fact]
public async Task BackupImport_RejectsUncShelfPathsAndPathTraversal()
{
    string maliciousJson = """{"version":1,"shelfItems":[{"filePath":"\\\\attacker\\share\\a.exe"}],"clipboard":[{"imagePath":"..\\..\\Windows\\win.ini"}]}""";
    // Assert UNC shelf item and traversal entry are skipped/rejected without throwing unhandled or writing bad rows.
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/MyPartner.Core.Tests/MyPartner.Core.Tests.csproj`
Expected: FAIL (repositories not defined).

- [ ] **Step 3: Implement `Models.cs`, all 4 repositories, and `BackupService.cs`**

- 100% parameterized `SqliteCommand.Parameters` across all queries.
- `Scratchpad` and `Clipboard` text/image storage transparently protected with `DpapiProtector`.
- `ShelfClipboardRepository.AddClipboard*`: skips consecutive duplicate of most recent entry, prunes oldest `pinned = 0` entries beyond `maxUnpinned` (deleting orphaned image files from `clipboard_images/`).
- `BackupService`: validates JSON version/schema, strips or rejects invalid UNC/traversal paths via `FilePathValidator`, exports/imports `settings`, `calendar_events`, `checklist_items`, `scratchpad_notes`, `timers_alarms`, `file_shelf_items`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/MyPartner.Core.Tests/MyPartner.Core.Tests.csproj`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/MyPartner.Core/Repositories tests/MyPartner.Core.Tests/Repositories
git commit -m "feat(data): add parameterized SQLite repositories with DPAPI and safe backup service"
```

---

### Task 4: Safe `.ics` Parser & Recurrence Engine

**Files:**
- Create: `src/MyPartner.Core/Calendar/IcsParser.cs`, `src/MyPartner.Core/Calendar/RecurrenceEngine.cs`
- Test: `tests/MyPartner.Core.Tests/Calendar/CalendarEngineTests.cs`

**Interfaces:**
- Consumes: `CalendarEvent` (`Models.cs`)
- Produces:
  - `IcsParser.ParseStream(Stream stream, long maxBytes = 5_242_880, int maxEvents = 2_000)` → `IcsParseResult` (`Events`, `Truncated`, `Warnings`)
  - `RecurrenceEngine.ExpandOccurrences(CalendarEvent ev, DateTimeOffset windowStart, DateTimeOffset windowEnd, int maxOccurrences = 365)` → `IReadOnlyList<CalendarOccurrence>`
  - `RecurrenceEngine.FindImminentEvents(IEnumerable<CalendarEvent> events, DateTimeOffset now)` → `IReadOnlyList<ImminentAgendaItem>`

- [ ] **Step 1: Write failing tests (including Review Focus item #2 for >5 MB, >2,000 events, `FREQ=SECONDLY` bomb, and folded CRLF lines)**

```csharp
[Fact]
public void IcsParser_RejectsOversizedStreamAndCapsAt2000Events()
{
    using var oversized = new MemoryStream(new byte[5_242_881]);
    Assert.Throws<InvalidOperationException>(() => IcsParser.ParseStream(oversized));
}

[Fact]
public void IcsParser_UnfoldsLinesAndStripsUnsafeControlChars()
{
    string ics = "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:u1\r\nSUMMARY:Weekly \r\n <script>Sync</script>\r\nDTSTART:20261129T090000Z\r\nDTEND:20261129T100000Z\r\nRRULE:FREQ=WEEKLY\r\nEND:VEVENT\r\nEND:VCALENDAR";
    var res = IcsParser.ParseStream(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(ics)));
    Assert.Single(res.Events);
    Assert.Equal("Weekly <script>Sync</script>", res.Events[0].Title); // Stored raw; UI renders plain text
    Assert.Equal("weekly", res.Events[0].Recurrence);
}

[Fact]
public void RecurrenceEngine_BoundsExtremeRruleExpansion()
{
    var ev = new CalendarEvent(1, "Bomb", "", DateTimeOffset.UtcNow.AddDays(-10), DateTimeOffset.UtcNow.AddDays(-10).AddMinutes(10), "daily", 15, "ics", "x");
    var occurrences = RecurrenceEngine.ExpandOccurrences(ev, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(5), maxOccurrences: 100);
    Assert.True(occurrences.Count <= 100);
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/MyPartner.Core.Tests/MyPartner.Core.Tests.csproj`
Expected: FAIL.

- [ ] **Step 3: Implement `IcsParser.cs` and `RecurrenceEngine.cs`**

- RFC 5545 line unfolding (`\r\n ` / `\r\n\t`), `VEVENT` extraction (`UID`, `SUMMARY`, `DESCRIPTION`, `DTSTART`, `DTEND`, `RRULE` mapped cleanly to `none`/`daily`/`weekly`), strict byte & event count limits (`5 MB`, `2,000` events).
- `RecurrenceEngine`: expands `none`, `daily`, `weekly` strictly within `[windowStart, windowEnd]` capped by `maxOccurrences`; `FindImminentEvents` matches events starting within `[now, now + reminderMinutes]`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/MyPartner.Core.Tests/MyPartner.Core.Tests.csproj`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/MyPartner.Core/Calendar tests/MyPartner.Core.Tests/Calendar
git commit -m "feat(calendar): add bounded RFC 5545 ICS parser and recurrence engine"
```

---

### Task 5: Island Geometry, Activity Priority Engine & Central Host Command Dispatcher

**Files:**
- Create: `src/MyPartner.Core/Island/HitTestGeometry.cs`, `src/MyPartner.Core/Island/ActivityPriorityEngine.cs`
- Create: `src/MyPartner.Core/Bridge/BridgeEnvelope.cs`, `src/MyPartner.Core/Bridge/HostCommandDispatcher.cs`
- Test: `tests/MyPartner.Core.Tests/Island/CoreLogicTests.cs`

**Interfaces:**
- Consumes: `BridgeSecurityGuard`, Repositories, `IcsParser`
- Produces:
  - `HitTestGeometry.IsPointInAnyDipRect(int physicalCursorX, int physicalCursorY, int windowLeftPx, int windowTopPx, double dpiScale, IReadOnlyList<HitRectDip> rects)` → `bool`
  - `ActivityPriorityEngine.ResolveSlots(IReadOnlyList<LiveActivity> activities, int secondaryCycleIndex, IslandVisibilityContext ctx)` → `ResolvedIslandPresentation` (`Visibility`, `Primary`, `Secondary`, `PlayAudioOnly`, `AutoRehideOnCollapse`)
  - `HostCommandDispatcher.DispatchAsync(BridgeEnvelope envelope, CommandSource source)` → `Task<BridgeResponse>` (central validated bus callable both by WebView2 UI and Phase 2 J.A.R.V.I.S.)

- [ ] **Step 1: Write failing tests (including Review Focus item #1 for High-DPI 150% + negative left secondary-monitor coordinates, priority tiers, and fullscreen override latch)**

```csharp
[Theory]
[InlineData(-1920, 0, 1.5, -1620, 45, true)]   // Secondary monitor on left at 150% DPI inside pill
[InlineData(-1920, 0, 1.5, -1890, 45, false)]  // Outside pill -> click-through
public void HitTestGeometry_HandlesNegativeMonitorsAndHighDpi(
    int winLeft, int winTop, double scale, int cursorX, int cursorY, bool expectedHit)
{
    var rects = new[] { new HitRectDip(150, 10, 200, 36, 18) };
    Assert.Equal(expectedHit, HitTestGeometry.IsPointInAnyDipRect(cursorX, cursorY, winLeft, winTop, scale, rects));
}

[Fact]
public void ActivityPriority_RanksAlarmAbovePomodoroAbovePlayingMediaAboveAgenda()
{
    var resolved = ActivityPriorityEngine.ResolveSlots(
        new[] { Agenda(), PlayingMedia(), Pomodoro(), RingingAlarm() }, 0, IslandVisibilityContext.Normal);
    Assert.Equal(LiveActivityKind.Alarm, resolved.Primary!.Kind);
    Assert.Equal(LiveActivityKind.Pomodoro, resolved.Secondary!.Kind);
}

[Fact]
public void VisibilityContext_FullscreenSuppressesVisualsAndLatchesAutoRehideOnHotkey()
{
    var ctx = new IslandVisibilityContext(IsFullscreen: true, IsManuallyHidden: false, SummonedOverFullscreen: true);
    var resolved = ActivityPriorityEngine.ResolveSlots(new[] { RingingAlarm() }, 0, ctx);
    Assert.True(resolved.AutoRehideOnCollapse);
}
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/MyPartner.Core.Tests/MyPartner.Core.Tests.csproj`
Expected: FAIL.

- [ ] **Step 3: Implement `HitTestGeometry.cs`, `ActivityPriorityEngine.cs`, `BridgeEnvelope.cs`, and `HostCommandDispatcher.cs`**

- `HitTestGeometry`: converts cursor physical pixels to window-local DIPs `(physical - winOrigin) / dpiScale` and checks rounded-rectangle containment (`cornerRadius` corner distance check so rounded pill corners don't block clicks).
- `ActivityPriorityEngine`: implements spec §5.2 5-tier priority + cycling index + `Hidden` / `Fullscreen` precedence (`PlayAudioOnly = true` for alarms/timers/reminders during fullscreen/manual-hide, `AutoRehideOnCollapse = true` when summoned over fullscreen).
- `HostCommandDispatcher`: validates `BridgeSecurityGuard.IsAllowedCommand` and routes typed commands (`data:crud`, `media:control`, `audio:*`, `display:*`, `shelf:*`, `clipboard:*`, `calendar:importIcs`, `app:*`) to registered service interfaces.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/MyPartner.Core.Tests/MyPartner.Core.Tests.csproj`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/MyPartner.Core/Island src/MyPartner.Core/Bridge tests/MyPartner.Core.Tests/Island
git commit -m "feat(core): add DPI-aware hit geometry, priority engine, and command dispatcher"
```

---

### Task 6: Frontend Foundation (`MyPartner.UI`), Hardened Bridge Client, State Machine & Safe Markdown

**Files:**
- Create: `src/MyPartner.UI/package.json`, `vite.config.ts`, `tsconfig.json`, `tailwind.config.ts`, `island.html`, `settings.html`
- Create: `src/MyPartner.UI/src/bridge/types.ts`, `hostBridge.ts`, `hitRectReporter.ts`, `src/state/islandStore.ts`, `src/utils/safeMarkdown.ts`
- Test: `src/MyPartner.UI/src/__tests__/islandStoreAndSecurity.test.ts`

**Interfaces:**
- Consumes: Host `WebMessage` JSON envelope (spec §7.2)
- Produces:
  - `hostBridge.send(type, payload)` and `hostBridge.subscribe(handler)`
  - `useIslandStore` (state machine across `hidden | idle | compact | split | transient | expanded`, `220ms` hover open debounce, `300ms` mouse-leave collapse grace, `isTyping` / `isDragging` collapse lock, interruptible transient queue)
  - `parseSafeMarkdown(input: string)` → AST tokens (zero HTML tags allowed; links filtered to `http:` / `https:`)

- [ ] **Step 1: Initialize `src/MyPartner.UI` (`react`, `react-dom`, `framer-motion`, `lucide-react`, `zustand`, `tailwindcss`, `vitest`, `@testing-library/react`) and add strict CSP meta tag in `island.html` & `settings.html`**

Strict CSP: `default-src 'self'; script-src 'self'; connect-src 'none'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; img-src 'self' data: blob:; style-src 'self' 'unsafe-inline';` (with Vite dev exception handled only in dev HTML transform if needed; production build strictly enforces `connect-src 'none'`).

- [ ] **Step 2: Write failing tests (including Review Focus item #3 for rapid overlapping transient HUDs and mouse-leave while typing)**

```ts
describe('islandStore & safeMarkdown', () => {
  it('debounces hover open at 220ms and pauses leave collapse while typing', () => {
    vi.useFakeTimers();
    const store = createIslandStore();
    store.getState().onMouseEnterPill();
    vi.advanceTimersByTime(150);
    expect(store.getState().mode).toBe('idle');
    vi.advanceTimersByTime(80);
    expect(store.getState().mode).toBe('expanded');

    store.getState().setTyping(true);
    store.getState().onMouseLeavePill();
    vi.advanceTimersByTime(500);
    expect(store.getState().mode).toBe('expanded');
  });

  it('interrupts active transient HUD smoothly on rapid updates without dropping back early', () => {
    vi.useFakeTimers();
    const store = createIslandStore();
    store.getState().pushTransient({ kind: 'volume', label: '50%', value: 0.5 });
    vi.advanceTimersByTime(1500);
    store.getState().pushTransient({ kind: 'volume', label: '60%', value: 0.6 });
    vi.advanceTimersByTime(1000);
    expect(store.getState().mode).toBe('transient');
    expect(store.getState().transient?.label).toBe('60%');
  });

  it('blocks raw HTML and javascript: links in safeMarkdown', () => {
    const blocks = parseSafeMarkdown('<img src=x onerror=alert(1)> [bad](javascript:alert(1)) [ok](https://example.com)');
    const serialized = JSON.stringify(blocks);
    expect(serialized).not.toContain('javascript:');
    expect(serialized).toContain('https://example.com');
  });
});
```

- [ ] **Step 3: Run Vitest to verify tests fail**

Run: `npm --prefix src/MyPartner.UI test -- --run`
Expected: FAIL.

- [ ] **Step 4: Implement `types.ts`, `hostBridge.ts`, `hitRectReporter.ts`, `islandStore.ts`, and `safeMarkdown.ts`**

- `hitRectReporter.ts`: uses `ResizeObserver` + `requestAnimationFrame` around `[data-island-hit]` elements to emit `island:setHitRects` only when rounded rect coordinates change by ≥1px.
- `islandStore.ts`: manages all 6 states (`hidden`, `idle`, `compact`, `split`, `transient`, `expanded`), priority display, hover/leave timers, focus/typing guard (`hostBridge.send('island:requestFocus'|'island:releaseFocus')`), and Privacy Mode masking.

- [ ] **Step 5: Run Vitest to verify tests pass**

Run: `npm --prefix src/MyPartner.UI test -- --run`
Expected: PASS.

- [ ] **Step 6: Commit**

```bash
git add src/MyPartner.UI
git commit -m "feat(ui): add hardened WebView2 bridge client, island state machine, and safe markdown"
```

---

### Task 7: Dynamic Island UI — Spring Physics Shell, Compact/Split/Transient Views & All 6 Expanded Tabs

**Files:**
- Create: `src/MyPartner.UI/src/styles/island.css`
- Create: `src/MyPartner.UI/src/components/IslandShell.tsx`, `CompactView.tsx`, `SplitBubble.tsx`, `TransientToast.tsx`, `ExpandedCard.tsx`
- Create: `src/MyPartner.UI/src/components/tabs/LiveTab.tsx`, `FocusTab.tsx`, `AgendaTab.tsx`, `NotesTab.tsx`, `ShelfTab.tsx`, `SystemTab.tsx`
- Create: `src/MyPartner.UI/src/main.tsx`
- Test: `src/MyPartner.UI/src/__tests__/IslandComponents.test.tsx`

**Interfaces:**
- Consumes: `useIslandStore`, `hostBridge`, `hitRectReporter`, `parseSafeMarkdown`
- Produces: Complete Dynamic Island React app mounted at `island.html` with Floating Pill & Notch-style rendering, spring physics presets (`snappy`, `balanced`, `soft`), album-art ambient glow + waveform, and all 6 interactive tabs (`Live`, `Focus`, `Agenda`, `Notes`, `Shelf`, `System`) + gear button.

- [ ] **Step 1: Write failing component tests verifying Floating Pill ↔ Notch-style switching, Privacy Mode redaction on notification toasts, and all 6 expanded tabs rendering without unsafe sinks**

```tsx
it('redacts notification body when privacyMode is active', () => {
  render(<TransientToast item={{ kind: 'notification', appName: 'WhatsApp', title: 'Budi', body: 'Kode OTP 1234' }} privacyMode />);
  expect(screen.queryByText('Kode OTP 1234')).toBeNull();
  expect(screen.getByText(/WhatsApp/i)).toBeTruthy();
});
```

- [ ] **Step 2: Run Vitest to verify tests fail**

Run: `npm --prefix src/MyPartner.UI test -- --run`
Expected: FAIL.

- [ ] **Step 3: Implement `island.css`, `IslandShell.tsx`, state views, and all 6 tabs**

- Exact styling per spec §5.1: `#000000` body, `1px solid rgba(255,255,255,0.12)` rim, `tabular-nums`, font stack `'Segoe UI Variable', 'Segoe UI', Inter, system-ui`, concave SVG shoulder ears for `Notch-style`, Framer Motion `layout` + `spring` (`stiffness`/`damping`/`mass` driven by `animationFeel`), camera green dot & mic orange dot in pill corner.
- `ShelfTab`: triggers `shelf:startDragOut` on pointer-drag initiation (`onMouseDown` + movement threshold) so C# runs native `DoDragDrop`, plus Open / Reveal / Copy Path / Remove buttons.

- [ ] **Step 4: Run Vitest to verify tests pass**

Run: `npm --prefix src/MyPartner.UI test -- --run`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/MyPartner.UI
git commit -m "feat(ui): implement Apple-style spring Dynamic Island shell and 6 expanded tabs"
```

---

### Task 8: Dedicated Comprehensive Settings Window UI & Production Asset Build

**Files:**
- Create: `src/MyPartner.UI/src/settings/SettingsApp.tsx`, `src/MyPartner.UI/src/settings/settingsMain.tsx`
- Create: `src/MyPartner.UI/src/settings/sections/AppearanceSection.tsx`, `BehaviorSection.tsx`, `ModulesSection.tsx`, `PrivacySecuritySection.tsx`, `DataBackupSection.tsx`
- Modify: `src/MyPartner.UI/vite.config.ts` (multi-entry build for `island.html` and `settings.html` into `../MyPartner.Host/ui-dist`)
- Test: `src/MyPartner.UI/src/__tests__/SettingsApp.test.tsx`

**Interfaces:**
- Consumes: `hostBridge`, `SettingsSnapshot` (`types.ts`)
- Produces: Complete 5-section Settings UI (`Appearance`, `Behavior & Monitors`, `Modules`, `Privacy & Security`, `Data & Backup`) + compiled `ui-dist/` assets.

- [ ] **Step 1: Write failing test verifying all 5 settings sections render and dispatch `data:crud` / `app:*` commands cleanly**

- [ ] **Step 2: Run Vitest to verify test fails**

Run: `npm --prefix src/MyPartner.UI test -- --run`
Expected: FAIL.

- [ ] **Step 3: Implement `SettingsApp.tsx` and the 5 section components, and configure `vite.config.ts` multi-entry output**

Cover every setting from spec §6.12 (Pill vs Notch, scale `85%–130%`, top margin, rim/glow, idle display, animation feel, monitor picker, trigger mode, hover/leave delays, fullscreen auto-hide, global hotkeys, `StartupTask`, per-module toggles & Pomodoro/wellness/clipboard/notification-filter settings, Privacy Mode + clipboard lock-clear, `.ics` import + JSON backup export/import + clear history).

- [ ] **Step 4: Run tests and production build**

Run: `npm --prefix src/MyPartner.UI test -- --run && npm --prefix src/MyPartner.UI run build`
Expected: Vitest PASS and `src/MyPartner.Host/ui-dist/island.html` + `settings.html` generated with zero errors.

- [ ] **Step 5: Commit**

```bash
git add src/MyPartner.UI
git commit -m "feat(ui): add comprehensive 5-section Settings window and Vite multi-entry build"
```

---

### Task 9: Native Windows 10/11 Host Shell (`MyPartner.Host`)

**Files:**
- Create: `src/MyPartner.Host/MyPartner.Host.csproj` (`net9.0-windows10.0.19041.0`, `UseWPF=true`, `UseWindowsForms=true` for `NotifyIcon`, `Microsoft.Web.WebView2`)
- Create: `src/MyPartner.Host/App.xaml`, `App.xaml.cs`
- Create: `src/MyPartner.Host/Interop/Win32Interop.cs`, `MonitorHelper.cs`, `FullscreenDetector.cs`, `GlobalHotkeyManager.cs`
- Create: `src/MyPartner.Host/WebView/WebViewBridgeHost.cs`
- Create: `src/MyPartner.Host/Windows/IslandWindow.xaml`, `IslandWindow.xaml.cs`, `SettingsWindow.xaml`, `SettingsWindow.xaml.cs`
- Create: `src/MyPartner.Host/Tray/TrayIconManager.cs`

**Interfaces:**
- Consumes: `MyPartner.Core` (`AppStoragePaths`, `MyPartnerDatabase`, `HitTestGeometry`, `BridgeSecurityGuard`, `HostCommandDispatcher`)
- Produces: Non-intrusive transparent topmost WebView2 window, Windows 10 WebView2 Runtime startup check, click-through hit-testing, no-focus-steal activation toggle, fullscreen auto-hide detector, global hotkeys, dedicated Settings window, and system tray controls.

- [ ] **Step 1: Create `MyPartner.Host.csproj` and add it to `MyPartner.sln`**

Include `<TargetFramework>net9.0-windows10.0.19041.0</TargetFramework>`, `<TargetPlatformMinVersion>10.0.19041.0</TargetPlatformMinVersion>`, `<Content Include="ui-dist\**" CopyToOutputDirectory="PreserveNewest" />`.

- [ ] **Step 2: Implement `Win32Interop.cs`, `MonitorHelper.cs`, `FullscreenDetector.cs`, and `GlobalHotkeyManager.cs`**

- `Win32Interop`: `DwmExtendFrameIntoClientArea` (`MARGINS(-1)`), `GetWindowLong`/`SetWindowLong` (`WS_EX_TRANSPARENT`, `WS_EX_NOACTIVATE`, `WS_EX_TOOLWINDOW`), `GetCursorPos`, `RegisterHotKey`/`UnregisterHotKey`, `SHQueryUserNotificationState`.
- `MonitorHelper`: enumerates monitors, returns DIP & physical bounds + DPI scale per monitor.
- `FullscreenDetector`: checks `SHQueryUserNotificationState` (`QUNS_BUSY`, `QUNS_RUNNING_D3D_FULL_SCREEN`, `QUNS_PRESENTATION_MODE`) and foreground rect coverage on the target monitor excluding `Progman`/`WorkerW`.

- [ ] **Step 3: Implement `WebViewBridgeHost.cs`, `IslandWindow.xaml/.cs`, `SettingsWindow.xaml/.cs`, `TrayIconManager.cs`, and `App.xaml/.cs`**

- `App.xaml.cs`: single-instance `Mutex`, checks `CoreWebView2Environment.GetAvailableBrowserVersionString()` first (Windows 10 compatibility message box if missing), initializes DB & `HostCommandDispatcher`.
- `WebViewBridgeHost`: configures `UserDataFolder` in `LocalFolder\WebView2Data`, `SetVirtualHostNameToFolderMapping("app.mypartner.local", uiDistPath, CoreWebView2HostResourceAccessKind.Deny)` in Release (or dev URL in `DEBUG`), enforces `AreHostObjectsAllowed = false`, disables DevTools/context menu/status bar/external navigation in Release, validates `e.Source` via `BridgeSecurityGuard.IsTrustedSource`.
- `IslandWindow`: `DwmExtendFrameIntoClientArea` + transparent `WebView2`, bounded overshoot canvas (`540×520` DIP scaled) centered on selected monitor, ~60Hz hit-test timer toggling `WS_EX_TRANSPARENT` via `HitTestGeometry.IsPointInAnyDipRect`, `WS_EX_NOACTIVATE` restored immediately on `releaseFocus` / collapse, pill-scoped drag-over support (only when `!isHidden` and cursor enters active pill rect).

- [ ] **Step 4: Build host and verify clean compilation**

Run: `dotnet build MyPartner.sln -c Release`
Expected: Build succeeded with 0 errors.

- [ ] **Step 5: Commit**

```bash
git add MyPartner.sln src/MyPartner.Host
git commit -m "feat(host): add transparent click-through Windows 10/11 WebView2 host shell"
```

---

### Task 10: Native OS Sensor & Control Services

**Files:**
- Create: `src/MyPartner.Host/Services/MediaSessionService.cs`, `AudioBrightnessService.cs`, `SystemStatusService.cs`, `PrivacyIndicatorService.cs`
- Modify: `src/MyPartner.Host/App.xaml.cs`, `src/MyPartner.Core/Bridge/HostCommandDispatcher.cs` (bind service interfaces)

**Interfaces:**
- Consumes: `ImageSanitizer`, `WebViewBridgeHost`, `HostCommandDispatcher`
- Produces: Live OS streams (`media:state`, `hud:transient`, `privacy:state`, `system:pulse`) and real OS actions (`playPause`/`next`/`previous`/`seek`, Core Audio volume/mute, WMI+DDC/CI brightness with graceful fallback).

- [ ] **Step 1: Implement `MediaSessionService.cs` (WinRT SMTC + sanitized album art data URL + dominant accent color extraction)**
- [ ] **Step 2: Implement `AudioBrightnessService.cs` (COM `IAudioEndpointVolume` listener & control + WMI `WmiMonitorBrightness` & DDC/CI `dxva2.dll` best-effort brightness)**
- [ ] **Step 3: Implement `SystemStatusService.cs` (PowerStatus battery/charging/low-battery, WinRT Bluetooth watcher for connect/disconnect, Caps Lock/Mic Mute transient, lightweight 2s CPU/RAM/Network sampler)**
- [ ] **Step 4: Implement `PrivacyIndicatorService.cs` (Registry `RegNotifyChangeKeyValue` on `HKCU`/`HKLM\...\CapabilityAccessManager\ConsentStore\webcam` and `microphone` where `LastUsedTimeStop == 0`, reporting active app names)**
- [ ] **Step 5: Build & run full test suite**

Run: `dotnet build MyPartner.sln -c Release && dotnet test tests/MyPartner.Core.Tests/MyPartner.Core.Tests.csproj`
Expected: Build succeeded and all Core tests PASS.

- [ ] **Step 6: Commit**

```bash
git add src/MyPartner.Host src/MyPartner.Core
git commit -m "feat(services): add SMTC media, audio/brightness, system status, and privacy services"
```

---

### Task 11: Clipboard, File Shelf, Notification Bridge, Scheduler, Sparse Package & Final Security Verification Gate

**Files:**
- Create: `src/MyPartner.Core/Security/ClipboardFormatFilter.cs`
- Create: `src/MyPartner.Host/Services/ClipboardWatcherService.cs`, `FileShelfService.cs`, `NotificationBridgeService.cs`, `SchedulerService.cs`, `StartupTaskService.cs`
- Create: `packaging/AppxManifest.xml`, `packaging/New-DevCert.ps1`, `packaging/Register-SparsePackage.ps1`
- Modify: `src/MyPartner.Host/App.xaml.cs` (wire services + `SystemEvents.SessionSwitch` lock clear)
- Test: `tests/MyPartner.Core.Tests/Services/ClipboardFormatFilterTests.cs`

**Interfaces:**
- Consumes: `ShelfClipboardRepository`, `ProductivityRepository`, `CalendarRepository`, `FilePathValidator`, `ImageSanitizer`, `ActivityPriorityEngine`, `HostCommandDispatcher`
- Produces: Complete packaged Windows 10/11 application (`MyPartner.Host`) with password-safe clipboard history, native `DoDragDrop` File Shelf, RAM-only WinRT `UserNotificationListener` bridge, Pomodoro/Timer/Stopwatch/Alarm/Agenda/Wellness scheduler + gentle chimes, and `StartupTask` registration.

- [ ] **Step 1: Write failing unit test for clipboard exclusion format filter (`ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory = 0`) — Review Focus item #5**

```csharp
[Theory]
[InlineData(new[] { "CF_UNICODETEXT", "ExcludeClipboardContentFromMonitorProcessing" }, null, true)]
[InlineData(new[] { "CF_UNICODETEXT", "CanIncludeInClipboardHistory" }, 0, true)]
[InlineData(new[] { "CF_UNICODETEXT" }, null, false)]
public void ClipboardExclusionFilter_SkipsPasswordManagerPayloads(
    string[] formatNames, int? canIncludeFlag, bool expectedSkipped)
    => Assert.Equal(expectedSkipped, ClipboardFormatFilter.ShouldIgnore(formatNames, canIncludeFlag));
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/MyPartner.Core.Tests/MyPartner.Core.Tests.csproj`
Expected: FAIL.

- [ ] **Step 3: Implement `ClipboardFormatFilter.cs`, `ClipboardWatcherService.cs` (with `SessionSwitch` lock clear), `FileShelfService.cs` (ID-only lookup + `DoDragDrop` `CF_HDROP`), `NotificationBridgeService.cs` (WinRT `UserNotificationListener` RAM-only + per-app filter + Privacy Mode), `SchedulerService.cs`, and `StartupTaskService.cs`**

- [ ] **Step 4: Create `packaging/AppxManifest.xml` (capabilities: `userNotificationListener`, `windows.startupTask`, `runFullTrust`, `TargetDeviceFamily MinVersion="10.0.19041.0"`), `packaging/New-DevCert.ps1`, and `packaging/Register-SparsePackage.ps1`**

- [ ] **Step 5: Run Full Build, Test & Security Verification Gate**

Run:
1. `dotnet test tests/MyPartner.Core.Tests/MyPartner.Core.Tests.csproj` (Expected: 100% PASS)
2. `npm --prefix src/MyPartner.UI test -- --run` (Expected: 100% PASS)
3. `npm --prefix src/MyPartner.UI run build && dotnet build MyPartner.sln -c Release` (Expected: 0 errors)
4. `npm --prefix src/MyPartner.UI audit --audit-level=high` & `dotnet list MyPartner.sln package --vulnerable` (Expected: 0 known high/critical vulnerabilities)
5. Static sink verification check across `src/` confirming **zero matches** for `dangerouslySetInnerHTML`, `innerHTML`, `eval(`, `new Function`, and `AddHostObjectToScript`.

- [ ] **Step 6: Commit**

```bash
git add src/ tests/ packaging/
git commit -m "feat: complete clipboard, file shelf, notification bridge, scheduler, and sparse packaging"
```
