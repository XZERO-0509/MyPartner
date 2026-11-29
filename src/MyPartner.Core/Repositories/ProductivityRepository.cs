using Microsoft.Data.Sqlite;
using MyPartner.Core.Storage;

namespace MyPartner.Core.Repositories;

/// <summary>
/// Manages Pomodoro sessions, timers/alarms, Mini Checklist items, and DPAPI-encrypted Scratchpad notes.
/// </summary>
public sealed class ProductivityRepository
{
    private readonly SqliteConnection _connection;

    public ProductivityRepository(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _connection = connection;
    }

    // ---------------- Pomodoro ----------------

    /// <summary>
    /// Logs a Pomodoro phase session to SQLite.
    /// </summary>
    public async Task<PomodoroSession> LogSessionAsync(
        long? taskId,
        string phase,
        int durationSec,
        bool completed,
        DateTimeOffset startedAt,
        DateTimeOffset? endedAt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phase);
        if (durationSec < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(durationSec), "Duration cannot be negative.");
        }

        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            INSERT INTO pomodoro_sessions (task_id, phase, duration_sec, completed, started_at, ended_at)
            VALUES (@taskId, @phase, @durationSec, @completed, @startedAt, @endedAt);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("@taskId", (object?)taskId ?? DBNull.Value);
        command.Parameters.AddWithValue("@phase", phase);
        command.Parameters.AddWithValue("@durationSec", durationSec);
        command.Parameters.AddWithValue("@completed", completed ? 1 : 0);
        command.Parameters.AddWithValue("@startedAt", SqliteTimestamp.FormatUtc(startedAt));
        command.Parameters.AddWithValue("@endedAt", endedAt.HasValue ? SqliteTimestamp.FormatUtc(endedAt.Value) : DBNull.Value);

        long id = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        return new PomodoroSession(id, taskId, phase, durationSec, completed, startedAt, endedAt);
    }

    /// <summary>
    /// Lists Pomodoro sessions ordered newest first.
    /// </summary>
    public async Task<IReadOnlyList<PomodoroSession>> ListSessionsAsync(CancellationToken cancellationToken = default)
    {
        List<PomodoroSession> sessions = [];
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, task_id, phase, duration_sec, completed, started_at, ended_at
            FROM pomodoro_sessions
            ORDER BY started_at DESC, id DESC;
            """;

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            sessions.Add(ReadPomodoroSession(reader));
        }

        return sessions;
    }

    /// <summary>
    /// Computes Pomodoro total, daily, and 7-day focus statistics relative to <paramref name="now"/>.
    /// </summary>
    public async Task<PomodoroStats> GetStatsAsync(
        DateTimeOffset? now = null,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset refNow = now ?? DateTimeOffset.UtcNow;
        DateTimeOffset dayStart = new(refNow.Year, refNow.Month, refNow.Day, 0, 0, 0, refNow.Offset);
        DateTimeOffset dayEnd = dayStart.AddDays(1);
        DateTimeOffset weekStart = dayStart.AddDays(-6);

        int totalSessions = 0;
        int completedSessions = 0;
        int totalFocusSeconds = 0;
        int todayFocusSeconds = 0;
        int weekFocusSeconds = 0;

        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT phase, duration_sec, completed, started_at
            FROM pomodoro_sessions;
            """;

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            totalSessions++;
            string phase = reader.GetString(0);
            int durationSec = reader.GetInt32(1);
            bool completed = reader.GetInt32(2) != 0;
            DateTimeOffset startedAt = SqliteTimestamp.Parse(reader.GetString(3));

            if (!completed)
            {
                continue;
            }

            completedSessions++;
            if (!string.Equals(phase, "focus", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            totalFocusSeconds += durationSec;
            if (startedAt >= dayStart && startedAt < dayEnd)
            {
                todayFocusSeconds += durationSec;
            }

            if (startedAt >= weekStart && startedAt < dayEnd)
            {
                weekFocusSeconds += durationSec;
            }
        }

        return new PomodoroStats(
            totalSessions,
            completedSessions,
            totalFocusSeconds,
            todayFocusSeconds,
            weekFocusSeconds);
    }

    // ---------------- Timers & Alarms ----------------

    /// <summary>
    /// Creates a timer (<c>kind = "timer"</c>) or alarm (<c>kind = "alarm"</c>).
    /// </summary>
    public async Task<TimerAlarmItem> CreateTimerAlarmAsync(
        string kind,
        string label,
        int? durationSec,
        DateTimeOffset? targetTime,
        string? recurrenceJson = null,
        bool enabled = true,
        CancellationToken cancellationToken = default)
    {
        ValidateTimerAlarmKind(kind);

        DateTimeOffset createdAt = DateTimeOffset.UtcNow;
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            INSERT INTO timers_alarms (kind, label, duration_sec, target_time, recurrence_json, enabled, created_at)
            VALUES (@kind, @label, @durationSec, @targetTime, @recurrenceJson, @enabled, @createdAt);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("@kind", kind);
        command.Parameters.AddWithValue("@label", label ?? string.Empty);
        command.Parameters.AddWithValue("@durationSec", (object?)durationSec ?? DBNull.Value);
        command.Parameters.AddWithValue("@targetTime", targetTime.HasValue ? SqliteTimestamp.FormatUtc(targetTime.Value) : DBNull.Value);
        command.Parameters.AddWithValue("@recurrenceJson", (object?)recurrenceJson ?? DBNull.Value);
        command.Parameters.AddWithValue("@enabled", enabled ? 1 : 0);
        command.Parameters.AddWithValue("@createdAt", SqliteTimestamp.FormatUtc(createdAt));

        long id = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        return new TimerAlarmItem(id, kind, label ?? string.Empty, durationSec, targetTime, recurrenceJson, enabled, createdAt);
    }

    /// <summary>
    /// Lists all configured timers and alarms.
    /// </summary>
    public async Task<IReadOnlyList<TimerAlarmItem>> ListTimersAlarmsAsync(CancellationToken cancellationToken = default)
    {
        List<TimerAlarmItem> items = [];
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, kind, label, duration_sec, target_time, recurrence_json, enabled, created_at
            FROM timers_alarms
            ORDER BY id ASC;
            """;

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(ReadTimerAlarm(reader));
        }

        return items;
    }

    /// <summary>
    /// Gets a timer or alarm by ID.
    /// </summary>
    public async Task<TimerAlarmItem?> GetTimerAlarmAsync(long id, CancellationToken cancellationToken = default)
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, kind, label, duration_sec, target_time, recurrence_json, enabled, created_at
            FROM timers_alarms
            WHERE id = @id;
            """;
        command.Parameters.AddWithValue("@id", id);

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadTimerAlarm(reader)
            : null;
    }

    /// <summary>
    /// Updates an existing timer or alarm.
    /// </summary>
    public async Task<TimerAlarmItem?> UpdateTimerAlarmAsync(
        long id,
        string label,
        int? durationSec,
        DateTimeOffset? targetTime,
        string? recurrenceJson,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            UPDATE timers_alarms
            SET label = @label,
                duration_sec = @durationSec,
                target_time = @targetTime,
                recurrence_json = @recurrenceJson,
                enabled = @enabled
            WHERE id = @id;
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@label", label ?? string.Empty);
        command.Parameters.AddWithValue("@durationSec", (object?)durationSec ?? DBNull.Value);
        command.Parameters.AddWithValue("@targetTime", targetTime.HasValue ? SqliteTimestamp.FormatUtc(targetTime.Value) : DBNull.Value);
        command.Parameters.AddWithValue("@recurrenceJson", (object?)recurrenceJson ?? DBNull.Value);
        command.Parameters.AddWithValue("@enabled", enabled ? 1 : 0);

        int affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return affected == 0 ? null : await GetTimerAlarmAsync(id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes a timer or alarm by ID.
    /// </summary>
    public async Task<bool> DeleteTimerAlarmAsync(long id, CancellationToken cancellationToken = default)
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "DELETE FROM timers_alarms WHERE id = @id;";
        command.Parameters.AddWithValue("@id", id);

        int affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return affected > 0;
    }

    // ---------------- Checklist ----------------

    /// <summary>
    /// Adds a new Mini Checklist item.
    /// </summary>
    public async Task<ChecklistItem> AddChecklistItemAsync(
        string text,
        int? sortOrder = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        int resolvedOrder;
        if (sortOrder.HasValue)
        {
            resolvedOrder = sortOrder.Value;
        }
        else
        {
            await using SqliteCommand maxOrderCmd = _connection.CreateCommand();
            maxOrderCmd.CommandText = "SELECT COALESCE(MAX(sort_order), -1) + 1 FROM checklist_items;";
            resolvedOrder = Convert.ToInt32(await maxOrderCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        }

        DateTimeOffset createdAt = DateTimeOffset.UtcNow;
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            INSERT INTO checklist_items (text, completed, is_focus_task, sort_order, created_at, completed_at)
            VALUES (@text, 0, 0, @sortOrder, @createdAt, NULL);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("@text", text);
        command.Parameters.AddWithValue("@sortOrder", resolvedOrder);
        command.Parameters.AddWithValue("@createdAt", SqliteTimestamp.FormatUtc(createdAt));

        long id = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        return new ChecklistItem(id, text, false, false, resolvedOrder, createdAt, null);
    }

    /// <summary>
    /// Lists all checklist items ordered by <c>sort_order</c>.
    /// </summary>
    public async Task<IReadOnlyList<ChecklistItem>> ListChecklistItemsAsync(CancellationToken cancellationToken = default)
    {
        List<ChecklistItem> items = [];
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, text, completed, is_focus_task, sort_order, created_at, completed_at
            FROM checklist_items
            ORDER BY sort_order ASC, id ASC;
            """;

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(ReadChecklistItem(reader));
        }

        return items;
    }

    /// <summary>
    /// Gets a checklist item by ID.
    /// </summary>
    public async Task<ChecklistItem?> GetChecklistItemAsync(long id, CancellationToken cancellationToken = default)
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, text, completed, is_focus_task, sort_order, created_at, completed_at
            FROM checklist_items
            WHERE id = @id;
            """;
        command.Parameters.AddWithValue("@id", id);

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadChecklistItem(reader)
            : null;
    }

    /// <summary>
    /// Updates a checklist item's text, completion status, and sort order.
    /// </summary>
    public async Task<ChecklistItem?> UpdateChecklistItemAsync(
        long id,
        string text,
        bool completed,
        int sortOrder,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        ChecklistItem? existing = await GetChecklistItemAsync(id, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return null;
        }

        DateTimeOffset? completedAt = completed
            ? existing.CompletedAt ?? DateTimeOffset.UtcNow
            : null;

        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            UPDATE checklist_items
            SET text = @text,
                completed = @completed,
                sort_order = @sortOrder,
                completed_at = @completedAt
            WHERE id = @id;
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@text", text);
        command.Parameters.AddWithValue("@completed", completed ? 1 : 0);
        command.Parameters.AddWithValue("@sortOrder", sortOrder);
        command.Parameters.AddWithValue("@completedAt", completedAt.HasValue ? SqliteTimestamp.FormatUtc(completedAt.Value) : DBNull.Value);

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return existing with
        {
            Text = text,
            Completed = completed,
            SortOrder = sortOrder,
            CompletedAt = completedAt,
        };
    }

    /// <summary>
    /// Deletes a checklist item by ID.
    /// </summary>
    public async Task<bool> DeleteChecklistItemAsync(long id, CancellationToken cancellationToken = default)
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "DELETE FROM checklist_items WHERE id = @id;";
        command.Parameters.AddWithValue("@id", id);

        int affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return affected > 0;
    }

    /// <summary>
    /// Atomically marks <paramref name="id"/> as the active Pomodoro focus task and clears any previous focus task.
    /// Returns <see langword="null"/> without modifying existing focus if <paramref name="id"/> does not exist.
    /// </summary>
    public async Task<ChecklistItem?> SetFocusTaskAsync(long id, CancellationToken cancellationToken = default)
    {
        await using SqliteTransaction tx = (SqliteTransaction)await _connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (SqliteCommand existsCmd = _connection.CreateCommand())
        {
            existsCmd.Transaction = tx;
            existsCmd.CommandText = "SELECT COUNT(1) FROM checklist_items WHERE id = @id;";
            existsCmd.Parameters.AddWithValue("@id", id);
            long exists = Convert.ToInt64(await existsCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
            if (exists == 0)
            {
                await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return null;
            }
        }

        await using (SqliteCommand clearCmd = _connection.CreateCommand())
        {
            clearCmd.Transaction = tx;
            clearCmd.CommandText = "UPDATE checklist_items SET is_focus_task = 0 WHERE is_focus_task != 0;";
            await clearCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (SqliteCommand setCmd = _connection.CreateCommand())
        {
            setCmd.Transaction = tx;
            setCmd.CommandText = "UPDATE checklist_items SET is_focus_task = 1 WHERE id = @id;";
            setCmd.Parameters.AddWithValue("@id", id);
            await setCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return await GetChecklistItemAsync(id, cancellationToken).ConfigureAwait(false);
    }

    // ---------------- Scratchpad (DPAPI encrypted) ----------------

    /// <summary>
    /// Creates a Scratchpad note, encrypting <paramref name="content"/> at rest with Windows DPAPI.
    /// </summary>
    public async Task<ScratchpadNote> CreateScratchpadNoteAsync(
        string title,
        string content,
        bool pinned = false,
        CancellationToken cancellationToken = default)
    {
        string safeTitle = title ?? string.Empty;
        string safeContent = content ?? string.Empty;
        byte[] cipherBytes = DpapiProtector.ProtectText(safeContent);
        DateTimeOffset updatedAt = DateTimeOffset.UtcNow;

        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            INSERT INTO scratchpad_notes (title, content, pinned, updated_at)
            VALUES (@title, @content, @pinned, @updatedAt);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("@title", safeTitle);
        command.Parameters.AddWithValue("@content", cipherBytes);
        command.Parameters.AddWithValue("@pinned", pinned ? 1 : 0);
        command.Parameters.AddWithValue("@updatedAt", SqliteTimestamp.FormatUtc(updatedAt));

        long id = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        return new ScratchpadNote(id, safeTitle, safeContent, pinned, updatedAt);
    }

    /// <summary>
    /// Reads and decrypts a Scratchpad note by ID.
    /// </summary>
    public async Task<ScratchpadNote?> GetScratchpadNoteAsync(long id, CancellationToken cancellationToken = default)
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, title, content, pinned, updated_at
            FROM scratchpad_notes
            WHERE id = @id;
            """;
        command.Parameters.AddWithValue("@id", id);

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadScratchpadNote(reader)
            : null;
    }

    /// <summary>
    /// Lists and decrypts all Scratchpad notes ordered with pinned notes first, then newest updated.
    /// </summary>
    public async Task<IReadOnlyList<ScratchpadNote>> ListScratchpadNotesAsync(CancellationToken cancellationToken = default)
    {
        List<ScratchpadNote> notes = [];
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, title, content, pinned, updated_at
            FROM scratchpad_notes
            ORDER BY pinned DESC, updated_at DESC, id DESC;
            """;

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            notes.Add(ReadScratchpadNote(reader));
        }

        return notes;
    }

    /// <summary>
    /// Updates and re-encrypts a Scratchpad note.
    /// </summary>
    public async Task<ScratchpadNote?> UpdateScratchpadNoteAsync(
        long id,
        string title,
        string content,
        bool pinned,
        CancellationToken cancellationToken = default)
    {
        string safeTitle = title ?? string.Empty;
        string safeContent = content ?? string.Empty;
        byte[] cipherBytes = DpapiProtector.ProtectText(safeContent);
        DateTimeOffset updatedAt = DateTimeOffset.UtcNow;

        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            UPDATE scratchpad_notes
            SET title = @title,
                content = @content,
                pinned = @pinned,
                updated_at = @updatedAt
            WHERE id = @id;
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@title", safeTitle);
        command.Parameters.AddWithValue("@content", cipherBytes);
        command.Parameters.AddWithValue("@pinned", pinned ? 1 : 0);
        command.Parameters.AddWithValue("@updatedAt", SqliteTimestamp.FormatUtc(updatedAt));

        int affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return affected == 0
            ? null
            : new ScratchpadNote(id, safeTitle, safeContent, pinned, updatedAt);
    }

    /// <summary>
    /// Deletes a Scratchpad note by ID.
    /// </summary>
    public async Task<bool> DeleteScratchpadNoteAsync(long id, CancellationToken cancellationToken = default)
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "DELETE FROM scratchpad_notes WHERE id = @id;";
        command.Parameters.AddWithValue("@id", id);

        int affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return affected > 0;
    }

    private static void ValidateTimerAlarmKind(string kind)
    {
        if (!string.Equals(kind, "timer", StringComparison.Ordinal) &&
            !string.Equals(kind, "alarm", StringComparison.Ordinal))
        {
            throw new ArgumentException("Kind must be 'timer' or 'alarm'.", nameof(kind));
        }
    }

    private static PomodoroSession ReadPomodoroSession(SqliteDataReader reader) =>
        new(
            reader.GetInt64(0),
            reader.IsDBNull(1) ? null : reader.GetInt64(1),
            reader.GetString(2),
            reader.GetInt32(3),
            reader.GetInt32(4) != 0,
            SqliteTimestamp.Parse(reader.GetString(5)),
            reader.IsDBNull(6) ? null : SqliteTimestamp.Parse(reader.GetString(6)));

    private static TimerAlarmItem ReadTimerAlarm(SqliteDataReader reader) =>
        new(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetInt32(3),
            reader.IsDBNull(4) ? null : SqliteTimestamp.Parse(reader.GetString(4)),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.GetInt32(6) != 0,
            SqliteTimestamp.Parse(reader.GetString(7)));

    private static ChecklistItem ReadChecklistItem(SqliteDataReader reader) =>
        new(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetInt32(2) != 0,
            reader.GetInt32(3) != 0,
            reader.GetInt32(4),
            SqliteTimestamp.Parse(reader.GetString(5)),
            reader.IsDBNull(6) ? null : SqliteTimestamp.Parse(reader.GetString(6)));

    private static ScratchpadNote ReadScratchpadNote(SqliteDataReader reader)
    {
        byte[] cipherBytes = (byte[])reader.GetValue(2);
        string plainText = DpapiProtector.UnprotectText(cipherBytes);
        return new ScratchpadNote(
            reader.GetInt64(0),
            reader.GetString(1),
            plainText,
            reader.GetInt32(3) != 0,
            SqliteTimestamp.Parse(reader.GetString(4)));
    }
}
