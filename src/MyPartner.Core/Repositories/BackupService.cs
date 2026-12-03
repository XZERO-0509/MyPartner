using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MyPartner.Core.Security;
using MyPartner.Core.Storage;

namespace MyPartner.Core.Repositories;

/// <summary>
/// Exports and safely imports local MyPartner application data as schema-validated JSON backups.
/// </summary>
public sealed class BackupService
{
    public const int CurrentBackupVersion = 1;
    public const int DefaultMaxJsonBytes = 10 * 1024 * 1024; // 10 MB
    public const int MaxBackupSettings = 256;
    public const int MaxBackupCalendarEvents = 2_000;
    public const int MaxBackupChecklistItems = 1_000;
    public const int MaxBackupScratchpadNotes = 500;
    public const int MaxBackupTimersAlarms = 256;
    public const int MaxBackupShelfItems = 500;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        MaxDepth = 32,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
    };

    private readonly SqliteConnection _connection;

    public BackupService(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _connection = connection;
    }

    /// <summary>
    /// Exports settings, calendar events, checklist items, decrypted scratchpad notes,
    /// timers/alarms, and file shelf references to a versioned JSON backup string.
    /// </summary>
    public async Task<string> ExportJsonAsync(CancellationToken cancellationToken = default)
    {
        SettingsRepository settingsRepo = new(_connection);
        ProductivityRepository prodRepo = new(_connection);
        CalendarRepository calendarRepo = new(_connection);
        ShelfClipboardRepository shelfRepo = new(_connection);

        IReadOnlyDictionary<string, JsonElement> settings = await settingsRepo.GetAllAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<CalendarEvent> calendarEvents = await calendarRepo.ListAllAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ChecklistItem> checklistItems = await prodRepo.ListChecklistItemsAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ScratchpadNote> scratchpadNotes = await prodRepo.ListScratchpadNotesAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<TimerAlarmItem> timersAlarms = await prodRepo.ListTimersAlarmsAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<FileShelfItem> shelfItems = await shelfRepo.ListShelfItemsAsync(cancellationToken).ConfigureAwait(false);

        BackupDocument document = new()
        {
            Version = CurrentBackupVersion,
            ExportedAt = DateTimeOffset.UtcNow,
            Settings = new Dictionary<string, JsonElement>(settings, StringComparer.Ordinal),
            CalendarEvents = calendarEvents.Select(e => new BackupCalendarEvent
            {
                Title = e.Title,
                Notes = e.Notes,
                StartAt = e.StartAt,
                EndAt = e.EndAt,
                Recurrence = e.Recurrence,
                ReminderMinutes = e.ReminderMinutes,
                Source = e.Source,
                ExternalUid = e.ExternalUid,
            }).ToList(),
            ChecklistItems = checklistItems.Select(c => new BackupChecklistItem
            {
                Text = c.Text,
                Completed = c.Completed,
                IsFocusTask = c.IsFocusTask,
                SortOrder = c.SortOrder,
                CreatedAt = c.CreatedAt,
                CompletedAt = c.CompletedAt,
            }).ToList(),
            ScratchpadNotes = scratchpadNotes.Select(n => new BackupScratchpadNote
            {
                Title = n.Title,
                Content = n.Content,
                Pinned = n.Pinned,
                UpdatedAt = n.UpdatedAt,
            }).ToList(),
            TimersAlarms = timersAlarms.Select(t => new BackupTimerAlarm
            {
                Kind = t.Kind,
                Label = t.Label,
                DurationSec = t.DurationSec,
                TargetTime = t.TargetTime,
                RecurrenceJson = t.RecurrenceJson,
                Enabled = t.Enabled,
                CreatedAt = t.CreatedAt,
            }).ToList(),
            ShelfItems = shelfItems.Select(s => new BackupShelfItem
            {
                FilePath = s.FilePath,
                DisplayName = s.DisplayName,
                FileSize = s.FileSize,
                AddedAt = s.AddedAt,
            }).ToList(),
        };

        return JsonSerializer.Serialize(document, SerializerOptions);
    }

    /// <summary>
    /// Validates and imports a JSON backup using the default 10 MB size limit.
    /// </summary>
    public Task<BackupImportResult> ImportJsonAsync(
        string json,
        CancellationToken cancellationToken = default) =>
        ImportJsonAsync(json, DefaultMaxJsonBytes, cancellationToken);

    /// <summary>
    /// Validates and imports a JSON backup, enforcing <paramref name="maxJsonBytes"/>, schema version,
    /// <see cref="FilePathValidator"/> checks on File Shelf paths, and traversal checks on clipboard image paths.
    /// Invalid items are skipped and recorded in <see cref="BackupImportResult.SkippedReasons"/> without throwing.
    /// </summary>
    public Task<BackupImportResult> ImportJsonAsync(
        string json,
        int maxJsonBytes,
        CancellationToken cancellationToken = default) =>
        ImportJsonAsync(json, maxJsonBytes, allowShelfItems: true, cancellationToken);

    /// <summary>
    /// Validates and imports a JSON backup with explicit control over whether <c>shelfItems</c> are allowed.
    /// </summary>
    public async Task<BackupImportResult> ImportJsonAsync(
        string json,
        int maxJsonBytes,
        bool allowShelfItems,
        CancellationToken cancellationToken = default)
    {
        if (maxJsonBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxJsonBytes), "Maximum JSON byte size must be positive.");
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            return Fail("Backup JSON payload is empty.");
        }

        if (Encoding.UTF8.GetByteCount(json) > maxJsonBytes)
        {
            return Fail($"Backup JSON exceeds the {maxJsonBytes} byte limit.");
        }

        BackupDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<BackupDocument>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            return Fail($"Invalid backup JSON format: {ex.Message}");
        }

        if (document is null)
        {
            return Fail("Backup JSON deserialized to null.");
        }

        if (document.Version != CurrentBackupVersion)
        {
            return Fail($"Unsupported backup version '{document.Version}'. Expected version {CurrentBackupVersion}.");
        }

        List<string> skippedReasons = [];
        int importedSettings = 0;
        int importedCalendar = 0;
        int importedChecklist = 0;
        int importedScratchpad = 0;
        int importedTimers = 0;
        int importedShelf = 0;

        await using SqliteTransaction tx = (SqliteTransaction)await _connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        SettingsRepository settingsRepo = new(_connection);
        CalendarRepository calendarRepo = new(_connection);

        importedSettings = await ImportSettingsAsync(document.Settings, settingsRepo, tx, skippedReasons, cancellationToken).ConfigureAwait(false);
        importedCalendar = await ImportCalendarEventsAsync(document.CalendarEvents, calendarRepo, tx, skippedReasons, cancellationToken).ConfigureAwait(false);
        importedChecklist = await ImportChecklistItemsAsync(document.ChecklistItems, tx, skippedReasons, cancellationToken).ConfigureAwait(false);
        importedScratchpad = await ImportScratchpadNotesAsync(document.ScratchpadNotes, tx, skippedReasons, cancellationToken).ConfigureAwait(false);
        importedTimers = await ImportTimersAlarmsAsync(document.TimersAlarms, tx, skippedReasons, cancellationToken).ConfigureAwait(false);
        importedShelf = await ImportShelfItemsAsync(document.ShelfItems, allowShelfItems, tx, skippedReasons, cancellationToken).ConfigureAwait(false);
        ValidateClipboardEntries(document.Clipboard, skippedReasons);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new BackupImportResult(
            Success: true,
            ImportedSettings: importedSettings,
            ImportedCalendarEvents: importedCalendar,
            ImportedChecklistItems: importedChecklist,
            ImportedScratchpadNotes: importedScratchpad,
            ImportedTimersAlarms: importedTimers,
            ImportedShelfItems: importedShelf,
            SkippedReasons: skippedReasons);
    }

    private static async Task<int> ImportSettingsAsync(
        Dictionary<string, JsonElement>? settings,
        SettingsRepository settingsRepo,
        SqliteTransaction tx,
        List<string> skippedReasons,
        CancellationToken cancellationToken)
    {
        if (settings is null || settings.Count == 0)
        {
            return 0;
        }

        int count = 0;
        foreach ((string key, JsonElement value) in settings)
        {
            if (count >= MaxBackupSettings)
            {
                skippedReasons.Add($"Truncated backup settings at safety limit ({MaxBackupSettings}).");
                break;
            }

            if (string.IsNullOrWhiteSpace(key))
            {
                skippedReasons.Add("Skipped setting with empty key.");
                continue;
            }

            if (key.Length > SettingsRepository.MaxKeyLength)
            {
                skippedReasons.Add($"Skipped setting with key exceeding {SettingsRepository.MaxKeyLength} characters.");
                continue;
            }

            if (Encoding.UTF8.GetByteCount(value.GetRawText()) > SettingsRepository.MaxValueJsonBytes)
            {
                skippedReasons.Add($"Skipped setting '{key}': value exceeds {SettingsRepository.MaxValueJsonBytes} bytes.");
                continue;
            }

            await settingsRepo.SetCoreAsync(key, value, tx, cancellationToken).ConfigureAwait(false);
            count++;
        }

        return count;
    }

    private static async Task<int> ImportCalendarEventsAsync(
        List<BackupCalendarEvent>? events,
        CalendarRepository calendarRepo,
        SqliteTransaction tx,
        List<string> skippedReasons,
        CancellationToken cancellationToken)
    {
        if (events is null || events.Count == 0)
        {
            return 0;
        }

        int count = 0;
        foreach (BackupCalendarEvent? item in events)
        {
            if (count >= MaxBackupCalendarEvents)
            {
                skippedReasons.Add($"Truncated backup calendar events at safety limit ({MaxBackupCalendarEvents}).");
                break;
            }

            if (item is null)
            {
                skippedReasons.Add("Skipped null calendar event entry.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(item.Title) ||
                !item.StartAt.HasValue ||
                !item.EndAt.HasValue ||
                item.EndAt.Value < item.StartAt.Value)
            {
                skippedReasons.Add("Skipped calendar event with missing title, missing timestamps, or invalid time range.");
                continue;
            }

            string source = string.IsNullOrWhiteSpace(item.Source) ? "local" : item.Source;
            if (source is not ("local" or "ics"))
            {
                skippedReasons.Add($"Skipped calendar event '{item.Title}': invalid source '{source}'.");
                continue;
            }

            string recurrence = string.IsNullOrWhiteSpace(item.Recurrence) ? "none" : item.Recurrence;
            if (recurrence is not ("none" or "daily" or "weekly"))
            {
                skippedReasons.Add($"Skipped calendar event '{item.Title}': invalid recurrence '{recurrence}'.");
                continue;
            }

            CalendarEvent ev = new(
                0,
                item.Title,
                item.Notes ?? string.Empty,
                item.StartAt.Value,
                item.EndAt.Value,
                recurrence,
                item.ReminderMinutes,
                source,
                item.ExternalUid);

            await calendarRepo.UpsertCoreAsync(ev, tx, cancellationToken).ConfigureAwait(false);
            count++;
        }

        return count;
    }

    private async Task<int> ImportChecklistItemsAsync(
        List<BackupChecklistItem>? items,
        SqliteTransaction tx,
        List<string> skippedReasons,
        CancellationToken cancellationToken)
    {
        if (items is null || items.Count == 0)
        {
            return 0;
        }

        bool hasImportedFocus = items.Any(i => i is not null && !string.IsNullOrWhiteSpace(i.Text) && i.IsFocusTask);
        if (hasImportedFocus)
        {
            await using SqliteCommand clearFocusCmd = _connection.CreateCommand();
            clearFocusCmd.Transaction = tx;
            clearFocusCmd.CommandText = "UPDATE checklist_items SET is_focus_task = 0 WHERE is_focus_task != 0;";
            await clearFocusCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        bool focusAssigned = false;
        int count = 0;
        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO checklist_items (text, completed, is_focus_task, sort_order, created_at, completed_at)
            VALUES (@text, @completed, @isFocusTask, @sortOrder, @createdAt, @completedAt);
            """;
        SqliteParameter textParam = cmd.Parameters.Add("@text", SqliteType.Text);
        SqliteParameter compParam = cmd.Parameters.Add("@completed", SqliteType.Integer);
        SqliteParameter focusParam = cmd.Parameters.Add("@isFocusTask", SqliteType.Integer);
        SqliteParameter sortParam = cmd.Parameters.Add("@sortOrder", SqliteType.Integer);
        SqliteParameter createdParam = cmd.Parameters.Add("@createdAt", SqliteType.Text);
        SqliteParameter compAtParam = cmd.Parameters.Add("@completedAt", SqliteType.Text);

        foreach (BackupChecklistItem? item in items)
        {
            if (count >= MaxBackupChecklistItems)
            {
                skippedReasons.Add($"Truncated backup checklist items at safety limit ({MaxBackupChecklistItems}).");
                break;
            }

            if (item is null)
            {
                skippedReasons.Add("Skipped null checklist item entry.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(item.Text))
            {
                skippedReasons.Add("Skipped checklist item with empty text.");
                continue;
            }

            bool assignFocus = item.IsFocusTask && !focusAssigned;
            if (assignFocus)
            {
                focusAssigned = true;
            }

            textParam.Value = item.Text;
            compParam.Value = item.Completed ? 1 : 0;
            focusParam.Value = assignFocus ? 1 : 0;
            sortParam.Value = item.SortOrder;
            createdParam.Value = SqliteTimestamp.FormatUtc(item.CreatedAt ?? DateTimeOffset.UtcNow);
            compAtParam.Value = item.CompletedAt.HasValue ? SqliteTimestamp.FormatUtc(item.CompletedAt.Value) : DBNull.Value;
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            count++;
        }

        return count;
    }

    private async Task<int> ImportScratchpadNotesAsync(
        List<BackupScratchpadNote>? notes,
        SqliteTransaction tx,
        List<string> skippedReasons,
        CancellationToken cancellationToken)
    {
        if (notes is null || notes.Count == 0)
        {
            return 0;
        }

        int count = 0;
        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO scratchpad_notes (title, content, pinned, updated_at)
            VALUES (@title, @content, @pinned, @updatedAt);
            """;
        SqliteParameter titleParam = cmd.Parameters.Add("@title", SqliteType.Text);
        SqliteParameter contentParam = cmd.Parameters.Add("@content", SqliteType.Blob);
        SqliteParameter pinnedParam = cmd.Parameters.Add("@pinned", SqliteType.Integer);
        SqliteParameter updatedParam = cmd.Parameters.Add("@updatedAt", SqliteType.Text);

        foreach (BackupScratchpadNote? note in notes)
        {
            if (count >= MaxBackupScratchpadNotes)
            {
                skippedReasons.Add($"Truncated backup scratchpad notes at safety limit ({MaxBackupScratchpadNotes}).");
                break;
            }

            if (note is null)
            {
                skippedReasons.Add("Skipped null scratchpad note entry.");
                continue;
            }

            titleParam.Value = note.Title ?? string.Empty;
            contentParam.Value = DpapiProtector.ProtectText(note.Content ?? string.Empty);
            pinnedParam.Value = note.Pinned ? 1 : 0;
            updatedParam.Value = SqliteTimestamp.FormatUtc(note.UpdatedAt ?? DateTimeOffset.UtcNow);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            count++;
        }

        return count;
    }

    private async Task<int> ImportTimersAlarmsAsync(
        List<BackupTimerAlarm>? items,
        SqliteTransaction tx,
        List<string> skippedReasons,
        CancellationToken cancellationToken)
    {
        if (items is null || items.Count == 0)
        {
            return 0;
        }

        int count = 0;
        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO timers_alarms (kind, label, duration_sec, target_time, recurrence_json, enabled, created_at)
            VALUES (@kind, @label, @durationSec, @targetTime, @recurrenceJson, @enabled, @createdAt);
            """;
        SqliteParameter kindParam = cmd.Parameters.Add("@kind", SqliteType.Text);
        SqliteParameter labelParam = cmd.Parameters.Add("@label", SqliteType.Text);
        SqliteParameter durParam = cmd.Parameters.Add("@durationSec", SqliteType.Integer);
        SqliteParameter targetParam = cmd.Parameters.Add("@targetTime", SqliteType.Text);
        SqliteParameter recParam = cmd.Parameters.Add("@recurrenceJson", SqliteType.Text);
        SqliteParameter enabledParam = cmd.Parameters.Add("@enabled", SqliteType.Integer);
        SqliteParameter createdParam = cmd.Parameters.Add("@createdAt", SqliteType.Text);

        foreach (BackupTimerAlarm? item in items)
        {
            if (count >= MaxBackupTimersAlarms)
            {
                skippedReasons.Add($"Truncated backup timers/alarms at safety limit ({MaxBackupTimersAlarms}).");
                break;
            }

            if (item is null)
            {
                skippedReasons.Add("Skipped null timer/alarm entry.");
                continue;
            }

            if (item.Kind is not ("timer" or "alarm"))
            {
                skippedReasons.Add($"Skipped timer/alarm with invalid kind '{item.Kind}'.");
                continue;
            }

            kindParam.Value = item.Kind;
            labelParam.Value = item.Label ?? string.Empty;
            durParam.Value = (object?)item.DurationSec ?? DBNull.Value;
            targetParam.Value = item.TargetTime.HasValue ? SqliteTimestamp.FormatUtc(item.TargetTime.Value) : DBNull.Value;
            recParam.Value = (object?)item.RecurrenceJson ?? DBNull.Value;
            enabledParam.Value = item.Enabled ? 1 : 0;
            createdParam.Value = SqliteTimestamp.FormatUtc(item.CreatedAt ?? DateTimeOffset.UtcNow);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            count++;
        }

        return count;
    }

    private async Task<int> ImportShelfItemsAsync(
        List<BackupShelfItem>? items,
        bool allowShelfItems,
        SqliteTransaction tx,
        List<string> skippedReasons,
        CancellationToken cancellationToken)
    {
        if (items is null || items.Count == 0)
        {
            return 0;
        }

        if (!allowShelfItems)
        {
            skippedReasons.Add("Skipped shelf items: inline backup import cannot register local file paths without native OS file picker or HostInternal.");
            return 0;
        }

        int count = 0;
        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO file_shelf_items (file_path, display_name, file_size, added_at)
            VALUES (@filePath, @displayName, @fileSize, @addedAt);
            """;
        SqliteParameter pathParam = cmd.Parameters.Add("@filePath", SqliteType.Text);
        SqliteParameter nameParam = cmd.Parameters.Add("@displayName", SqliteType.Text);
        SqliteParameter sizeParam = cmd.Parameters.Add("@fileSize", SqliteType.Integer);
        SqliteParameter addedParam = cmd.Parameters.Add("@addedAt", SqliteType.Text);

        foreach (BackupShelfItem? item in items)
        {
            if (count >= MaxBackupShelfItems)
            {
                skippedReasons.Add($"Truncated backup shelf items at safety limit ({MaxBackupShelfItems}).");
                break;
            }

            if (item is null)
            {
                skippedReasons.Add("Skipped null shelf item entry.");
                continue;
            }

            PathValidationResult validation = FilePathValidator.ValidateLocalPath(item.FilePath);
            if (!validation.IsValid)
            {
                skippedReasons.Add($"Skipped shelf item '{item.FilePath}': {validation.RejectionReason}");
                continue;
            }

            string canonicalPath = validation.CanonicalPath;
            if (FilePathValidator.ContainsReparsePointInPath(canonicalPath))
            {
                skippedReasons.Add($"Skipped shelf item '{item.FilePath}': symlinks and reparse points are not allowed.");
                continue;
            }
            string displayName = string.IsNullOrWhiteSpace(item.DisplayName)
                ? Path.GetFileName(canonicalPath)
                : item.DisplayName;
            if (string.IsNullOrEmpty(displayName))
            {
                displayName = canonicalPath;
            }

            long fileSize = File.Exists(canonicalPath)
                ? new FileInfo(canonicalPath).Length
                : Math.Max(0L, item.FileSize ?? 0L);

            pathParam.Value = canonicalPath;
            nameParam.Value = displayName;
            sizeParam.Value = fileSize;
            addedParam.Value = SqliteTimestamp.FormatUtc(item.AddedAt ?? DateTimeOffset.UtcNow);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            count++;
        }

        return count;
    }

    private static void ValidateClipboardEntries(
        List<BackupClipboardItem>? clipboardItems,
        List<string> skippedReasons)
    {
        if (clipboardItems is null || clipboardItems.Count == 0)
        {
            return;
        }

        foreach (BackupClipboardItem? item in clipboardItems)
        {
            if (item is null)
            {
                skippedReasons.Add("Skipped null clipboard backup entry.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(item.ImagePath))
            {
                skippedReasons.Add("Skipped clipboard backup entry without a valid relative image path.");
                continue;
            }

            if (!IsSafeRelativeClipboardImagePath(item.ImagePath))
            {
                skippedReasons.Add($"Skipped clipboard image path '{item.ImagePath}': path traversal or outside clipboard_images directory.");
            }
            else
            {
                skippedReasons.Add($"Skipped clipboard image reference '{item.ImagePath}': external image import is not supported without local encrypted blob.");
            }
        }
    }

    private static bool IsSafeRelativeClipboardImagePath(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath) ||
            rawPath.IndexOf('\0') >= 0 ||
            rawPath.IndexOf(':') >= 0 ||
            rawPath.StartsWith('\\') ||
            rawPath.StartsWith('/') ||
            Path.IsPathRooted(rawPath))
        {
            return false;
        }

        string[] segments = rawPath.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length is 0 or > 2)
        {
            return false;
        }

        foreach (string segment in segments)
        {
            if (segment is "." or "..")
            {
                return false;
            }
        }

        if (segments.Length == 2 && !string.Equals(segments[0], "clipboard_images", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private static BackupImportResult Fail(string errorMessage) =>
        new(false, 0, 0, 0, 0, 0, 0, [], errorMessage);

    private sealed class BackupDocument
    {
        public int Version { get; set; }
        public DateTimeOffset ExportedAt { get; set; }
        public Dictionary<string, JsonElement>? Settings { get; set; }
        public List<BackupCalendarEvent>? CalendarEvents { get; set; }
        public List<BackupChecklistItem>? ChecklistItems { get; set; }
        public List<BackupScratchpadNote>? ScratchpadNotes { get; set; }
        public List<BackupTimerAlarm>? TimersAlarms { get; set; }
        public List<BackupShelfItem>? ShelfItems { get; set; }
        public List<BackupClipboardItem>? Clipboard { get; set; }
    }

    private sealed class BackupCalendarEvent
    {
        public string? Title { get; set; }
        public string? Notes { get; set; }
        public DateTimeOffset? StartAt { get; set; }
        public DateTimeOffset? EndAt { get; set; }
        public string? Recurrence { get; set; }
        public int ReminderMinutes { get; set; } = 15;
        public string? Source { get; set; }
        public string? ExternalUid { get; set; }
    }

    private sealed class BackupChecklistItem
    {
        public string? Text { get; set; }
        public bool Completed { get; set; }
        public bool IsFocusTask { get; set; }
        public int SortOrder { get; set; }
        public DateTimeOffset? CreatedAt { get; set; }
        public DateTimeOffset? CompletedAt { get; set; }
    }

    private sealed class BackupScratchpadNote
    {
        public string? Title { get; set; }
        public string? Content { get; set; }
        public bool Pinned { get; set; }
        public DateTimeOffset? UpdatedAt { get; set; }
    }

    private sealed class BackupTimerAlarm
    {
        public string? Kind { get; set; }
        public string? Label { get; set; }
        public int? DurationSec { get; set; }
        public DateTimeOffset? TargetTime { get; set; }
        public string? RecurrenceJson { get; set; }
        public bool Enabled { get; set; } = true;
        public DateTimeOffset? CreatedAt { get; set; }
    }

    private sealed class BackupShelfItem
    {
        public string? FilePath { get; set; }
        public string? DisplayName { get; set; }
        public long? FileSize { get; set; }
        public DateTimeOffset? AddedAt { get; set; }
    }

    private sealed class BackupClipboardItem
    {
        public string? ContentType { get; set; }
        public string? ImagePath { get; set; }
    }
}
