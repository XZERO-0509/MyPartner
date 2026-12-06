using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;
using MyPartner.Core.Storage;
using Xunit;

namespace MyPartner.Core.Tests.Repositories;

public sealed class RepositoriesAndBackupTests : IDisposable
{
    private readonly List<string> _tempDirs = [];

    private string CreateTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"mp-repo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    private async Task<(SqliteConnection Connection, AppStoragePaths Paths)> CreateInitializedDbAsync()
    {
        AppStoragePaths paths = AppStoragePaths.Resolve(CreateTempDir());
        SqliteConnection connection = await MyPartnerDatabase.InitializeAsync(paths.DbPath);
        return (connection, paths);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (string dir in _tempDirs)
        {
            if (Directory.Exists(dir))
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch (IOException)
                {
                    // Best-effort cleanup on Windows.
                }
            }
        }
    }

    [Fact]
    public async Task SettingsRepository_RoundTripsAndUpsertsJsonValues()
    {
        (SqliteConnection conn, _) = await CreateInitializedDbAsync();
        await using (conn)
        {
            SettingsRepository repo = new(conn);

            using JsonDocument themeDoc = JsonDocument.Parse("""{"style":"pill","scale":1.1}""");
            using JsonDocument dndDoc = JsonDocument.Parse("true");
            await repo.SetAsync("appearance", themeDoc.RootElement);
            await repo.SetAsync("dnd", dndDoc.RootElement);

            using JsonDocument updatedDnd = JsonDocument.Parse("false");
            await repo.SetAsync("dnd", updatedDnd.RootElement);

            IReadOnlyDictionary<string, JsonElement> all = await repo.GetAllAsync();
            Assert.Equal(2, all.Count);
            Assert.Equal("pill", all["appearance"].GetProperty("style").GetString());
            Assert.Equal(1.1, all["appearance"].GetProperty("scale").GetDouble(), 3);
            Assert.False(all["dnd"].GetBoolean());
        }
    }

    [Fact]
    public async Task ProductivityRepository_ChecklistFocusTaskAndPomodoroStatsWork()
    {
        (SqliteConnection conn, _) = await CreateInitializedDbAsync();
        await using (conn)
        {
            ProductivityRepository repo = new(conn);

            ChecklistItem first = await repo.AddChecklistItemAsync("Write tests");
            ChecklistItem second = await repo.AddChecklistItemAsync("Implement repos");

            ChecklistItem? focused1 = await repo.SetFocusTaskAsync(first.Id);
            Assert.NotNull(focused1);
            Assert.True(focused1!.IsFocusTask);

            ChecklistItem? focused2 = await repo.SetFocusTaskAsync(second.Id);
            Assert.NotNull(focused2);
            Assert.True(focused2!.IsFocusTask);

            // Unknown ID should return null and preserve the current focus task.
            ChecklistItem? missingFocus = await repo.SetFocusTaskAsync(999_999);
            Assert.Null(missingFocus);

            IReadOnlyList<ChecklistItem> items = await repo.ListChecklistItemsAsync();
            Assert.Equal(2, items.Count);
            Assert.False(items.Single(i => i.Id == first.Id).IsFocusTask);
            Assert.True(items.Single(i => i.Id == second.Id).IsFocusTask);

            DateTimeOffset now = new(2026, 11, 29, 14, 0, 0, TimeSpan.Zero);
            await repo.LogSessionAsync(second.Id, "focus", 1500, completed: true, now.AddMinutes(-30), now.AddMinutes(-5));
            await repo.LogSessionAsync(second.Id, "shortBreak", 300, completed: true, now.AddMinutes(-5), now);
            await repo.LogSessionAsync(second.Id, "focus", 600, completed: false, now.AddDays(-2), now.AddDays(-2).AddMinutes(10));
            await repo.LogSessionAsync(null, "focus", 900, completed: true, now.AddDays(-3), now.AddDays(-3).AddMinutes(15));
            await repo.LogSessionAsync(null, "focus", 1200, completed: true, now.AddDays(-20), now.AddDays(-20).AddMinutes(20));

            PomodoroStats stats = await repo.GetStatsAsync(now);
            Assert.Equal(5, stats.TotalSessions);
            Assert.Equal(4, stats.CompletedSessions);
            Assert.Equal(3600, stats.TotalFocusSeconds);
            Assert.Equal(1500, stats.TodayFocusSeconds);
            Assert.Equal(2400, stats.WeekFocusSeconds);
        }
    }

    [Fact]
    public async Task ProductivityRepository_TimersAlarmsCrudAndValidation()
    {
        (SqliteConnection conn, _) = await CreateInitializedDbAsync();
        await using (conn)
        {
            ProductivityRepository repo = new(conn);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repo.CreateTimerAlarmAsync("invalid", "Bad", 60, null));

            TimerAlarmItem timer = await repo.CreateTimerAlarmAsync("timer", "Tea", 180, null);
            TimerAlarmItem alarm = await repo.CreateTimerAlarmAsync(
                "alarm",
                "Standup",
                null,
                new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.Zero),
                """["Mon","Tue"]""",
                enabled: true);

            IReadOnlyList<TimerAlarmItem> list = await repo.ListTimersAlarmsAsync();
            Assert.Equal(2, list.Count);
            Assert.Equal("Tea", list.Single(x => x.Id == timer.Id).Label);

            TimerAlarmItem? updated = await repo.UpdateTimerAlarmAsync(alarm.Id, "Daily Standup", null, alarm.TargetTime, alarm.RecurrenceJson, false);
            Assert.NotNull(updated);
            Assert.Equal("Daily Standup", updated!.Label);
            Assert.False(updated.Enabled);

            Assert.True(await repo.DeleteTimerAlarmAsync(timer.Id));
            Assert.False(await repo.DeleteTimerAlarmAsync(timer.Id));
        }
    }

    [Fact]
    public async Task ScratchpadAndClipboard_StoreDpapiCiphertextInSqlite()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            ProductivityRepository prodRepo = new(conn);
            ShelfClipboardRepository clipRepo = new(conn, paths.ClipboardImagesDir);

            const string secretNote = "API_TOKEN=super-secret-note-123";
            const string secretClip = "OTP: 849201 confidential";

            ScratchpadNote note = await prodRepo.CreateScratchpadNoteAsync("Secrets", secretNote, pinned: true);
            ClipboardEntry? clip = await clipRepo.AddClipboardTextAsync(secretClip);

            Assert.NotNull(clip);
            Assert.Equal(secretNote, (await prodRepo.GetScratchpadNoteAsync(note.Id))!.Content);
            Assert.Equal(secretClip, (await clipRepo.ListClipboardEntriesAsync()).Single().TextContent);

            await using SqliteCommand rawNoteCmd = conn.CreateCommand();
            rawNoteCmd.CommandText = "SELECT content FROM scratchpad_notes WHERE id = @id;";
            rawNoteCmd.Parameters.AddWithValue("@id", note.Id);
            byte[] rawNoteBytes = (byte[])(await rawNoteCmd.ExecuteScalarAsync())!;
            Assert.DoesNotContain("super-secret-note-123", Encoding.UTF8.GetString(rawNoteBytes));
            Assert.Equal(secretNote, DpapiProtector.UnprotectText(rawNoteBytes));

            await using SqliteCommand rawClipCmd = conn.CreateCommand();
            rawClipCmd.CommandText = "SELECT text_content FROM clipboard_history WHERE id = @id;";
            rawClipCmd.Parameters.AddWithValue("@id", clip!.Id);
            byte[] rawClipBytes = (byte[])(await rawClipCmd.ExecuteScalarAsync())!;
            Assert.DoesNotContain("849201", Encoding.UTF8.GetString(rawClipBytes));
            Assert.Equal(secretClip, DpapiProtector.UnprotectText(rawClipBytes));
        }
    }

    [Fact]
    public async Task CalendarRepository_ListRangeUpsertDeleteAndBulkImportIcs()
    {
        (SqliteConnection conn, _) = await CreateInitializedDbAsync();
        await using (conn)
        {
            CalendarRepository repo = new(conn);
            DateTimeOffset day = new(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);

            CalendarEvent local = await repo.UpsertAsync(
                new CalendarEvent(0, "Local Meeting", "Notes", day, day.AddHours(1), "none", 15, "local", null));
            CalendarEvent recurringOld = await repo.UpsertAsync(
                new CalendarEvent(0, "Daily Sync", "", day.AddDays(-10), day.AddDays(-10).AddMinutes(15), "daily", 10, "local", null));
            await repo.UpsertAsync(
                new CalendarEvent(0, "Next Month", "", day.AddDays(40), day.AddDays(40).AddHours(1), "none", 15, "local", null));

            IReadOnlyList<CalendarEvent> range = await repo.ListRangeAsync(day.AddHours(-1), day.AddDays(1));
            Assert.Equal(2, range.Count);
            Assert.Contains(range, e => e.Id == local.Id);
            Assert.Contains(range, e => e.Id == recurringOld.Id);

            int imported = await repo.BulkImportIcsEventsAsync(
            [
                new CalendarEvent(0, "ICS 1", "v1", day.AddHours(2), day.AddHours(3), "none", 15, "ics", "uid-1"),
                new CalendarEvent(0, "ICS 1 Updated", "v2", day.AddHours(2), day.AddHours(3), "none", 30, "ics", "uid-1"),
            ]);
            Assert.Equal(2, imported);

            IReadOnlyList<CalendarEvent> afterIcs = await repo.ListRangeAsync(day.AddHours(-1), day.AddDays(1));
            CalendarEvent icsEvent = afterIcs.Single(e => e.ExternalUid == "uid-1");
            Assert.Equal("ICS 1 Updated", icsEvent.Title);
            Assert.Equal(30, icsEvent.ReminderMinutes);

            Assert.True(await repo.DeleteAsync(local.Id));
            Assert.Null(await repo.GetByIdAsync(local.Id));
        }
    }

    [Fact]
    public async Task ShelfRepository_ValidatesPathsAndHandlesMissingFilesByIdLookup()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            ShelfClipboardRepository repo = new(conn, paths.ClipboardImagesDir);

            await Assert.ThrowsAsync<ArgumentException>(() => repo.AddShelfItemAsync(@"\\attacker\share\evil.exe"));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.AddShelfItemAsync(@"C:\Users\me\..\..\Windows\win.ini"));
            await Assert.ThrowsAsync<ArgumentException>(() => repo.AddShelfItemAsync("file:///C:/test.txt"));

            string samplePath = Path.Combine(paths.BaseDir, "report.pdf");
            await File.WriteAllTextAsync(samplePath, "pdf-content");

            FileShelfItem added = await repo.AddShelfItemAsync(samplePath);
            Assert.Equal(Path.GetFullPath(samplePath), added.FilePath);
            Assert.Equal("report.pdf", added.DisplayName);
            Assert.True(added.FileSize > 0);

            Assert.Null(await repo.GetShelfItemByIdAsync(999_999));

            // Delete backing file on disk; ID lookup returns item and validator reports Missing.
            File.Delete(samplePath);
            FileShelfItem? fetched = await repo.GetShelfItemByIdAsync(added.Id);
            Assert.NotNull(fetched);
            Assert.Equal(FileOpenAction.Missing, FilePathValidator.DetermineOpenAction(fetched!.FilePath));

            Assert.True(await repo.RemoveShelfItemAsync(added.Id));
            Assert.Empty(await repo.ListShelfItemsAsync());
        }
    }

    [Fact]
    public async Task Clipboard_DeduplicatesConsecutiveAndPreservesPinnedItemsUnderCap()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            ShelfClipboardRepository repo = new(conn, paths.ClipboardImagesDir);

            ClipboardEntry pinned = (await repo.AddClipboardTextAsync("keep-me-pinned", maxUnpinned: 20))!;
            ClipboardEntry? toggled = await repo.ToggleClipboardPinAsync(pinned.Id);
            Assert.NotNull(toggled);
            Assert.True(toggled!.Pinned);

            for (int i = 1; i <= 25; i++)
            {
                ClipboardEntry? inserted = await repo.AddClipboardTextAsync($"item-{i}", maxUnpinned: 20);
                Assert.NotNull(inserted);
            }

            // Consecutive duplicate of item-25 must be skipped.
            ClipboardEntry? duplicate = await repo.AddClipboardTextAsync("item-25", maxUnpinned: 20);
            Assert.Null(duplicate);

            IReadOnlyList<ClipboardEntry> all = await repo.ListClipboardEntriesAsync();
            Assert.Equal(21, all.Count);
            Assert.Single(all, e => e.Pinned && e.TextContent == "keep-me-pinned");
            List<ClipboardEntry> unpinned = all.Where(e => !e.Pinned).ToList();
            Assert.Equal(20, unpinned.Count);
            Assert.DoesNotContain(unpinned, e => e.TextContent == "item-1");
            Assert.DoesNotContain(unpinned, e => e.TextContent == "item-5");
            Assert.Contains(unpinned, e => e.TextContent == "item-6");
            Assert.Contains(unpinned, e => e.TextContent == "item-25");
        }
    }

    [Fact]
    public async Task ClipboardImages_EncryptOnDiskDeduplicateAndDeleteOrphanFilesOnPrune()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            ShelfClipboardRepository repo = new(conn, paths.ClipboardImagesDir);
            byte[] png1 = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01];
            byte[] png2 = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x02];
            byte[] png3 = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x03];

            ClipboardEntry img1 = (await repo.AddClipboardImageAsync(png1, paths.ClipboardImagesDir, maxUnpinned: 2))!;
            Assert.Null(await repo.AddClipboardImageAsync(png1, paths.ClipboardImagesDir, maxUnpinned: 2));

            string encryptedFile1 = Path.Combine(paths.ClipboardImagesDir, img1.ImagePath!);
            Assert.True(File.Exists(encryptedFile1));
            byte[] rawDiskBytes = await File.ReadAllBytesAsync(encryptedFile1);
            Assert.NotEqual(png1, rawDiskBytes);
            Assert.Equal(png1, await repo.ReadClipboardImageBytesAsync(img1.Id, paths.ClipboardImagesDir));

            ClipboardEntry img2 = (await repo.AddClipboardImageAsync(png2, paths.ClipboardImagesDir, maxUnpinned: 2))!;
            ClipboardEntry img3 = (await repo.AddClipboardImageAsync(png3, paths.ClipboardImagesDir, maxUnpinned: 2))!;

            // img1 was pruned when img3 pushed unpinned count past 2; its file must be deleted.
            Assert.False(File.Exists(encryptedFile1));
            Assert.True(File.Exists(Path.Combine(paths.ClipboardImagesDir, img2.ImagePath!)));
            Assert.True(File.Exists(Path.Combine(paths.ClipboardImagesDir, img3.ImagePath!)));

            int cleared = await repo.ClearUnpinnedClipboardAsync();
            Assert.Equal(2, cleared);
            Assert.Empty(Directory.GetFiles(paths.ClipboardImagesDir));
        }
    }

    [Fact]
    public async Task BackupService_RoundTripsValidDataAcrossDatabases()
    {
        (SqliteConnection sourceConn, AppStoragePaths sourcePaths) = await CreateInitializedDbAsync();
        string exportedJson;
        string validFile = Path.Combine(sourcePaths.BaseDir, "notes.txt");
        await File.WriteAllTextAsync(validFile, "hello");

        await using (sourceConn)
        {
            SettingsRepository settings = new(sourceConn);
            ProductivityRepository prod = new(sourceConn);
            CalendarRepository cal = new(sourceConn);
            ShelfClipboardRepository shelf = new(sourceConn, sourcePaths.ClipboardImagesDir);

            using JsonDocument doc = JsonDocument.Parse("25");
            await settings.SetAsync("pomodoroFocusMinutes", doc.RootElement);
            await prod.AddChecklistItemAsync("Ship Phase 1");
            await prod.CreateScratchpadNoteAsync("Pin", "My private note", pinned: true);
            await prod.CreateTimerAlarmAsync("timer", "Break", 300, null);
            await cal.UpsertAsync(new CalendarEvent(
                0,
                "Review",
                "Code",
                new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 11, 29, 11, 0, 0, TimeSpan.Zero),
                "weekly",
                15,
                "local",
                null));
            await shelf.AddShelfItemAsync(validFile);

            BackupService backup = new(sourceConn);
            exportedJson = await backup.ExportJsonAsync();
        }

        (SqliteConnection targetConn, AppStoragePaths targetPaths) = await CreateInitializedDbAsync();
        await using (targetConn)
        {
            BackupService targetBackup = new(targetConn);
            BackupImportResult result = await targetBackup.ImportJsonAsync(exportedJson);

            Assert.True(result.Success);
            Assert.Equal(1, result.ImportedSettings);
            Assert.Equal(1, result.ImportedCalendarEvents);
            Assert.Equal(1, result.ImportedChecklistItems);
            Assert.Equal(1, result.ImportedScratchpadNotes);
            Assert.Equal(1, result.ImportedTimersAlarms);
            Assert.Equal(1, result.ImportedShelfItems);
            Assert.Empty(result.SkippedReasons);

            ProductivityRepository targetProd = new(targetConn);
            ScratchpadNote restoredNote = (await targetProd.ListScratchpadNotesAsync()).Single();
            Assert.Equal("My private note", restoredNote.Content);

            ShelfClipboardRepository targetShelf = new(targetConn, targetPaths.ClipboardImagesDir);
            Assert.Equal(Path.GetFullPath(validFile), (await targetShelf.ListShelfItemsAsync()).Single().FilePath);
        }
    }

    [Fact]
    public async Task AiRepository_EncryptsMessagesAndSecretsAndExcludesKeysFromBackup()
    {
        const string RawGeminiKey = "AIzaSy-Secret-Demo-Key-9876";
        (SqliteConnection conn, AppStoragePaths _) = await CreateInitializedDbAsync();
        await using (conn)
        {
            var aiRepo = new AiRepository(conn);
            var savedSecret = await aiRepo.SaveProviderSecretAsync("gemini", RawGeminiKey);
            Assert.True(savedSecret.HasKey);
            Assert.Equal("••••9876", savedSecret.KeyHint);

            var maskedInfo = await aiRepo.GetProviderSecretInfoAsync("gemini");
            Assert.True(maskedInfo.HasKey);
            Assert.Equal("••••9876", maskedInfo.KeyHint);
            Assert.Equal(RawGeminiKey, await aiRepo.GetDecryptedProviderSecretAsync("gemini"));

            var session = await aiRepo.CreateSessionAsync("JLPT N2 Prep", "chat", "gemini", "gemini-2.5-flash");
            await aiRepo.AppendMessageAsync(session.Id, "user", "Explain わけにはいかない with examples");
            var loaded = await aiRepo.GetSessionAsync(session.Id);
            Assert.NotNull(loaded);
            Assert.Single(loaded!.Messages);
            Assert.Contains("わけにはいかない", loaded.Messages[0].Content);

            BackupService backup = new(conn);
            string backupJson = await backup.ExportJsonAsync();
            Assert.DoesNotContain(RawGeminiKey, backupJson, StringComparison.Ordinal);
            Assert.DoesNotContain("わけにはいかない", backupJson, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task BackupImport_RejectsUncShelfPathsAndPathTraversal()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            string maliciousJson = """
                {
                  "version": 1,
                  "shelfItems": [
                    { "filePath": "\\\\attacker\\share\\a.exe" },
                    { "filePath": "C:\\temp\\..\\Windows\\System32\\cmd.exe" }
                  ],
                  "clipboard": [
                    { "imagePath": "..\\..\\Windows\\win.ini" },
                    { "imagePath": "C:\\Windows\\win.ini" },
                    { "imagePath": "other_dir/evil.png" }
                  ]
                }
                """;

            BackupService service = new(conn);
            BackupImportResult result = await service.ImportJsonAsync(maliciousJson);

            Assert.True(result.Success);
            Assert.Equal(0, result.ImportedShelfItems);
            Assert.Equal(5, result.SkippedReasons.Count);

            ShelfClipboardRepository shelf = new(conn, paths.ClipboardImagesDir);
            Assert.Empty(await shelf.ListShelfItemsAsync());
            Assert.Empty(await shelf.ListClipboardEntriesAsync());
        }
    }

    [Fact]
    public async Task BackupImport_RejectsOversizedOrUnsupportedVersionOrMalformedJson()
    {
        (SqliteConnection conn, _) = await CreateInitializedDbAsync();
        await using (conn)
        {
            BackupService service = new(conn);

            BackupImportResult badVersion = await service.ImportJsonAsync("""{"version":99}""");
            Assert.False(badVersion.Success);
            Assert.NotNull(badVersion.ErrorMessage);

            BackupImportResult malformed = await service.ImportJsonAsync("{not-json");
            Assert.False(malformed.Success);
            Assert.NotNull(malformed.ErrorMessage);

            string oversized = $$"""{"version":1,"notes":"{{new string('a', 2048)}}"}""";
            BackupImportResult tooBig = await service.ImportJsonAsync(oversized, maxJsonBytes: 512);
            Assert.False(tooBig.Success);
            Assert.NotNull(tooBig.ErrorMessage);
        }
    }

    [Fact]
    public async Task BackupImport_EnforcesSingleFocusTaskInvariantAcrossImport()
    {
        (SqliteConnection conn, _) = await CreateInitializedDbAsync();
        await using (conn)
        {
            ProductivityRepository prod = new(conn);
            await prod.AddChecklistItemAsync("Existing item");
            ChecklistItem existingFocus = await prod.AddChecklistItemAsync("Old focus");
            await prod.SetFocusTaskAsync(existingFocus.Id);

            string json = """
                {
                  "version": 1,
                  "checklistItems": [
                    { "text": "Imported focus 1", "isFocusTask": true, "sortOrder": 1 },
                    { "text": "Imported focus 2", "isFocusTask": true, "sortOrder": 2 }
                  ]
                }
                """;

            BackupService service = new(conn);
            BackupImportResult result = await service.ImportJsonAsync(json);

            Assert.True(result.Success);
            Assert.Equal(2, result.ImportedChecklistItems);

            IReadOnlyList<ChecklistItem> items = await prod.ListChecklistItemsAsync();
            Assert.Single(items, i => i.IsFocusTask);
            Assert.Equal("Imported focus 1", items.Single(i => i.IsFocusTask).Text);
        }
    }

    [Fact]
    public async Task ClipboardImages_PruneViaTextAndClearUnpinned_DeleteOrphanFilesWithoutConstructorDir()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            ShelfClipboardRepository repo = new(conn);
            byte[] png1 = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x11];
            byte[] png2 = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x22];

            ClipboardEntry img1 = (await repo.AddClipboardImageAsync(png1, paths.ClipboardImagesDir, maxUnpinned: 2))!;
            string encryptedFile1 = Path.Combine(paths.ClipboardImagesDir, img1.ImagePath!);
            Assert.True(File.Exists(encryptedFile1));

            // Pruning img1 via AddClipboardTextAsync must delete the orphaned image file on disk.
            await repo.AddClipboardTextAsync("text-1", maxUnpinned: 2);
            await repo.AddClipboardTextAsync("text-2", maxUnpinned: 2);
            Assert.False(File.Exists(encryptedFile1));

            ClipboardEntry img2 = (await repo.AddClipboardImageAsync(png2, paths.ClipboardImagesDir, maxUnpinned: 2))!;
            string encryptedFile2 = Path.Combine(paths.ClipboardImagesDir, img2.ImagePath!);
            Assert.True(File.Exists(encryptedFile2));

            // ClearUnpinnedClipboardAsync() without arguments must delete img2's file on disk.
            int cleared = await repo.ClearUnpinnedClipboardAsync();
            Assert.Equal(2, cleared);
            Assert.Empty(Directory.GetFiles(paths.ClipboardImagesDir));
        }
    }

    [Fact]
    public async Task ClipboardImages_ThrowInvalidOperationWhenOrphanFilesExistAndImagesDirUnknown()
    {
        (SqliteConnection conn, AppStoragePaths paths) = await CreateInitializedDbAsync();
        await using (conn)
        {
            ShelfClipboardRepository writer = new(conn);
            byte[] png1 = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x33];

            ClipboardEntry img = (await writer.AddClipboardImageAsync(png1, paths.ClipboardImagesDir, maxUnpinned: 5))!;
            string imgFile = Path.Combine(paths.ClipboardImagesDir, img.ImagePath!);
            Assert.True(File.Exists(imgFile));

            // New instance without constructor clipboardImagesDir and without AddClipboardImageAsync called.
            ShelfClipboardRepository noDirRepo = new(conn);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                noDirRepo.AddClipboardTextAsync("overflow", maxUnpinned: 0));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                noDirRepo.ClearUnpinnedClipboardAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                noDirRepo.DeleteClipboardEntryAsync(img.Id));

            // DB row and backing encrypted image file remain consistent when cleanup cannot run.
            Assert.NotNull(await noDirRepo.GetClipboardEntryAsync(img.Id));
            Assert.True(File.Exists(imgFile));

            // Non-image operations that do not orphan image files still work.
            ClipboardEntry textEntry = (await noDirRepo.AddClipboardTextAsync("safe-text", maxUnpinned: 5))!;
            Assert.True(await noDirRepo.DeleteClipboardEntryAsync(textEntry.Id));
        }
    }

    [Fact]
    public async Task BackupImport_SkipsNullArrayEntriesAndCalendarEventsWithMissingTimestamps()
    {
        (SqliteConnection conn, _) = await CreateInitializedDbAsync();
        await using (conn)
        {
            string json = """
                {
                  "version": 1,
                  "calendarEvents": [
                    null,
                    { "title": "Missing Both" },
                    { "title": "Missing End", "startAt": "2026-11-29T10:00:00Z" },
                    { "title": "Missing Start", "endAt": "2026-11-29T11:00:00Z" },
                    { "title": "Valid Event", "startAt": "2026-11-29T10:00:00Z", "endAt": "2026-11-29T11:00:00Z" }
                  ],
                  "checklistItems": [
                    null,
                    { "text": "Valid task", "isFocusTask": true }
                  ],
                  "scratchpadNotes": [
                    null,
                    { "title": "Valid note", "content": "Hello" }
                  ],
                  "timersAlarms": [
                    null,
                    { "kind": "timer", "label": "Valid timer", "durationSec": 60 }
                  ],
                  "shelfItems": [
                    null
                  ],
                  "clipboard": [
                    null
                  ]
                }
                """;

            BackupService service = new(conn);
            BackupImportResult result = await service.ImportJsonAsync(json);

            Assert.True(result.Success);
            Assert.Equal(1, result.ImportedCalendarEvents);
            Assert.Equal(1, result.ImportedChecklistItems);
            Assert.Equal(1, result.ImportedScratchpadNotes);
            Assert.Equal(1, result.ImportedTimersAlarms);
            Assert.Equal(0, result.ImportedShelfItems);
            Assert.Equal(9, result.SkippedReasons.Count);

            CalendarRepository calendar = new(conn);
            IReadOnlyList<CalendarEvent> events = await calendar.ListRangeAsync(
                new DateTimeOffset(2026, 11, 29, 0, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero));
            CalendarEvent importedEvent = Assert.Single(events);
            Assert.Equal("Valid Event", importedEvent.Title);
        }
    }

    [Fact]
    public async Task SettingsRepository_RejectsOversizedKeysAndValues()
    {
        (SqliteConnection conn, _) = await CreateInitializedDbAsync();
        await using (conn)
        {
            SettingsRepository repo = new(conn);
            using JsonDocument okDoc = JsonDocument.Parse("true");
            string overlongKey = new('k', SettingsRepository.MaxKeyLength + 1);
            await Assert.ThrowsAsync<ArgumentException>(() => repo.SetAsync(overlongKey, okDoc.RootElement.Clone()));

            string hugeValue = JsonSerializer.Serialize(new string('v', SettingsRepository.MaxValueJsonBytes + 10));
            using JsonDocument hugeDoc = JsonDocument.Parse(hugeValue);
            await Assert.ThrowsAsync<ArgumentException>(() => repo.SetAsync("validKey", hugeDoc.RootElement.Clone()));
        }
    }

    [Fact]
    public async Task BackupImport_CapsExcessTimersAndSettingsAndRecordsReason()
    {
        (SqliteConnection conn, _) = await CreateInitializedDbAsync();
        await using (conn)
        {
            var settings = new Dictionary<string, object>();
            for (int i = 0; i < BackupService.MaxBackupSettings + 10; i++)
            {
                settings[$"k{i}"] = i;
            }

            var timers = Enumerable.Range(0, BackupService.MaxBackupTimersAlarms + 10)
                .Select(i => new { kind = "timer", label = $"T{i}", durationSec = 60 })
                .ToArray();

            string json = JsonSerializer.Serialize(new
            {
                version = 1,
                settings,
                timersAlarms = timers,
            });

            BackupService service = new(conn);
            BackupImportResult result = await service.ImportJsonAsync(json);

            Assert.True(result.Success);
            Assert.Equal(BackupService.MaxBackupSettings, result.ImportedSettings);
            Assert.Equal(BackupService.MaxBackupTimersAlarms, result.ImportedTimersAlarms);
            Assert.Contains(result.SkippedReasons, r => r.Contains("Truncated backup settings", StringComparison.Ordinal));
            Assert.Contains(result.SkippedReasons, r => r.Contains("Truncated backup timers/alarms", StringComparison.Ordinal));
        }
    }
}
