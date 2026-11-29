using Microsoft.Data.Sqlite;

namespace MyPartner.Core.Repositories;

/// <summary>
/// Manages local and ICS-imported calendar events in SQLite.
/// </summary>
public sealed class CalendarRepository
{
    private readonly SqliteConnection _connection;

    public CalendarRepository(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _connection = connection;
    }

    /// <summary>
    /// Lists non-recurring events intersecting [<paramref name="from"/>, <paramref name="to"/>]
    /// as well as recurring events starting on or before <paramref name="to"/>.
    /// </summary>
    public async Task<IReadOnlyList<CalendarEvent>> ListRangeAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken = default)
    {
        if (to < from)
        {
            return [];
        }

        List<CalendarEvent> events = [];
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, title, notes, start_at, end_at, recurrence, reminder_minutes, source, external_uid, created_at
            FROM calendar_events
            WHERE start_at <= @to AND (end_at >= @from OR recurrence != 'none')
            ORDER BY start_at ASC, id ASC;
            """;
        command.Parameters.AddWithValue("@from", SqliteTimestamp.FormatUtc(from));
        command.Parameters.AddWithValue("@to", SqliteTimestamp.FormatUtc(to));

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            events.Add(ReadEvent(reader));
        }

        return events;
    }

    internal async Task<IReadOnlyList<CalendarEvent>> ListAllAsync(CancellationToken cancellationToken = default)
    {
        List<CalendarEvent> events = [];
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, title, notes, start_at, end_at, recurrence, reminder_minutes, source, external_uid, created_at
            FROM calendar_events
            ORDER BY start_at ASC, id ASC;
            """;

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            events.Add(ReadEvent(reader));
        }

        return events;
    }

    /// <summary>
    /// Gets a calendar event by ID.
    /// </summary>
    public async Task<CalendarEvent?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, title, notes, start_at, end_at, recurrence, reminder_minutes, source, external_uid, created_at
            FROM calendar_events
            WHERE id = @id;
            """;
        command.Parameters.AddWithValue("@id", id);

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadEvent(reader)
            : null;
    }

    /// <summary>
    /// Inserts or updates a calendar event. Matches by <see cref="CalendarEvent.Id"/> when positive,
    /// or by <c>(source='ics', external_uid)</c> when importing ICS events.
    /// </summary>
    public async Task<CalendarEvent> UpsertAsync(
        CalendarEvent ev,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ev);
        return await UpsertCoreAsync(ev, transaction: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes a calendar event by ID.
    /// </summary>
    public async Task<bool> DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "DELETE FROM calendar_events WHERE id = @id;";
        command.Parameters.AddWithValue("@id", id);

        int affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return affected > 0;
    }

    /// <summary>
    /// Imports a batch of ICS events in a single transaction, deduplicating by <c>external_uid</c>.
    /// </summary>
    public async Task<int> BulkImportIcsEventsAsync(
        IEnumerable<CalendarEvent> events,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(events);

        await using SqliteTransaction tx = (SqliteTransaction)await _connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        int count = 0;

        foreach (CalendarEvent item in events)
        {
            CalendarEvent normalized = item with { Source = "ics" };
            await UpsertCoreAsync(normalized, tx, cancellationToken).ConfigureAwait(false);
            count++;
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return count;
    }

    internal async Task<CalendarEvent> UpsertCoreAsync(
        CalendarEvent ev,
        SqliteTransaction? transaction,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ev.Title);
        if (ev.EndAt < ev.StartAt)
        {
            throw new ArgumentException("Event EndAt cannot precede StartAt.", nameof(ev));
        }

        string source = ValidateSource(ev.Source);
        string recurrence = ValidateRecurrence(ev.Recurrence);
        string notes = ev.Notes ?? string.Empty;
        string? externalUid = string.IsNullOrWhiteSpace(ev.ExternalUid) ? null : ev.ExternalUid.Trim();

        long? existingId = ev.Id > 0 ? ev.Id : null;
        if (existingId is null && source == "ics" && externalUid is not null)
        {
            await using SqliteCommand lookupCmd = _connection.CreateCommand();
            lookupCmd.Transaction = transaction;
            lookupCmd.CommandText = """
                SELECT id
                FROM calendar_events
                WHERE source = 'ics' AND external_uid = @externalUid
                LIMIT 1;
                """;
            lookupCmd.Parameters.AddWithValue("@externalUid", externalUid);
            object? found = await lookupCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            if (found is not null and not DBNull)
            {
                existingId = Convert.ToInt64(found);
            }
        }

        if (existingId.HasValue)
        {
            await using SqliteCommand updateCmd = _connection.CreateCommand();
            updateCmd.Transaction = transaction;
            updateCmd.CommandText = """
                UPDATE calendar_events
                SET title = @title,
                    notes = @notes,
                    start_at = @startAt,
                    end_at = @endAt,
                    recurrence = @recurrence,
                    reminder_minutes = @reminderMinutes,
                    source = @source,
                    external_uid = @externalUid
                WHERE id = @id;
                """;
            updateCmd.Parameters.AddWithValue("@id", existingId.Value);
            AddEventParameters(updateCmd, ev.Title, notes, ev.StartAt, ev.EndAt, recurrence, ev.ReminderMinutes, source, externalUid);

            int affected = await updateCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (affected > 0)
            {
                return ev with
                {
                    Id = existingId.Value,
                    Notes = notes,
                    Recurrence = recurrence,
                    Source = source,
                    ExternalUid = externalUid,
                };
            }
        }

        DateTimeOffset createdAt = ev.CreatedAt ?? DateTimeOffset.UtcNow;
        await using SqliteCommand insertCmd = _connection.CreateCommand();
        insertCmd.Transaction = transaction;
        insertCmd.CommandText = """
            INSERT INTO calendar_events (title, notes, start_at, end_at, recurrence, reminder_minutes, source, external_uid, created_at)
            VALUES (@title, @notes, @startAt, @endAt, @recurrence, @reminderMinutes, @source, @externalUid, @createdAt);
            SELECT last_insert_rowid();
            """;
        AddEventParameters(insertCmd, ev.Title, notes, ev.StartAt, ev.EndAt, recurrence, ev.ReminderMinutes, source, externalUid);
        insertCmd.Parameters.AddWithValue("@createdAt", SqliteTimestamp.FormatUtc(createdAt));

        long newId = Convert.ToInt64(await insertCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        return ev with
        {
            Id = newId,
            Notes = notes,
            Recurrence = recurrence,
            Source = source,
            ExternalUid = externalUid,
            CreatedAt = createdAt,
        };
    }

    private static void AddEventParameters(
        SqliteCommand command,
        string title,
        string notes,
        DateTimeOffset startAt,
        DateTimeOffset endAt,
        string recurrence,
        int reminderMinutes,
        string source,
        string? externalUid)
    {
        command.Parameters.AddWithValue("@title", title);
        command.Parameters.AddWithValue("@notes", notes);
        command.Parameters.AddWithValue("@startAt", SqliteTimestamp.FormatUtc(startAt));
        command.Parameters.AddWithValue("@endAt", SqliteTimestamp.FormatUtc(endAt));
        command.Parameters.AddWithValue("@recurrence", recurrence);
        command.Parameters.AddWithValue("@reminderMinutes", reminderMinutes);
        command.Parameters.AddWithValue("@source", source);
        command.Parameters.AddWithValue("@externalUid", (object?)externalUid ?? DBNull.Value);
    }

    private static string ValidateSource(string source)
    {
        if (string.Equals(source, "local", StringComparison.Ordinal) ||
            string.Equals(source, "ics", StringComparison.Ordinal))
        {
            return source;
        }

        throw new ArgumentException("Calendar event source must be 'local' or 'ics'.", nameof(source));
    }

    private static string ValidateRecurrence(string recurrence)
    {
        if (string.IsNullOrWhiteSpace(recurrence))
        {
            return "none";
        }

        if (string.Equals(recurrence, "none", StringComparison.Ordinal) ||
            string.Equals(recurrence, "daily", StringComparison.Ordinal) ||
            string.Equals(recurrence, "weekly", StringComparison.Ordinal))
        {
            return recurrence;
        }

        throw new ArgumentException("Calendar recurrence must be 'none', 'daily', or 'weekly'.", nameof(recurrence));
    }

    private static CalendarEvent ReadEvent(SqliteDataReader reader) =>
        new(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetString(2),
            SqliteTimestamp.Parse(reader.GetString(3)),
            SqliteTimestamp.Parse(reader.GetString(4)),
            reader.GetString(5),
            reader.GetInt32(6),
            reader.GetString(7),
            reader.IsDBNull(8) ? null : reader.GetString(8),
            SqliteTimestamp.Parse(reader.GetString(9)));
}
