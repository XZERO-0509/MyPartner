using System.IO;
using Microsoft.Data.Sqlite;

namespace MyPartner.Core.Storage;

/// <summary>
/// Initializes and manages the local MyPartner SQLite database schema.
/// </summary>
public static class MyPartnerDatabase
{
    /// <summary>
    /// Current SQLite schema version stored via <c>PRAGMA user_version</c>.
    /// </summary>
    public const int CurrentSchemaVersion = 3;

    private const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS settings (
            key TEXT PRIMARY KEY,
            value_json TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS checklist_items (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            text TEXT NOT NULL,
            completed INTEGER NOT NULL DEFAULT 0,
            is_focus_task INTEGER NOT NULL DEFAULT 0,
            sort_order INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL,
            completed_at TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS pomodoro_sessions (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            task_id INTEGER NULL REFERENCES checklist_items(id) ON DELETE SET NULL,
            phase TEXT NOT NULL,
            duration_sec INTEGER NOT NULL,
            completed INTEGER NOT NULL DEFAULT 0,
            started_at TEXT NOT NULL,
            ended_at TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS timers_alarms (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            kind TEXT NOT NULL CHECK (kind IN ('timer', 'alarm')),
            label TEXT NOT NULL DEFAULT '',
            duration_sec INTEGER NULL,
            target_time TEXT NULL,
            recurrence_json TEXT NULL,
            enabled INTEGER NOT NULL DEFAULT 1,
            created_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS calendar_events (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            title TEXT NOT NULL,
            notes TEXT NOT NULL DEFAULT '',
            start_at TEXT NOT NULL,
            end_at TEXT NOT NULL,
            recurrence TEXT NOT NULL DEFAULT 'none',
            reminder_minutes INTEGER NOT NULL DEFAULT 15,
            source TEXT NOT NULL DEFAULT 'local' CHECK (source IN ('local', 'ics')),
            external_uid TEXT NULL,
            created_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS scratchpad_notes (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            title TEXT NOT NULL DEFAULT '',
            content BLOB NOT NULL,
            pinned INTEGER NOT NULL DEFAULT 0,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS file_shelf_items (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            file_path TEXT NOT NULL,
            display_name TEXT NOT NULL,
            file_size INTEGER NOT NULL DEFAULT 0,
            added_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS clipboard_history (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            content_type TEXT NOT NULL CHECK (content_type IN ('text', 'image')),
            text_content BLOB NULL,
            image_path TEXT NULL,
            pinned INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS ai_sessions (
            id TEXT PRIMARY KEY,
            title TEXT NOT NULL,
            mode TEXT NOT NULL CHECK (mode IN ('chat', 'translate', 'document')),
            provider_id TEXT NOT NULL,
            model_name TEXT NOT NULL,
            pinned INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS ai_messages (
            id TEXT PRIMARY KEY,
            session_id TEXT NOT NULL REFERENCES ai_sessions(id) ON DELETE CASCADE,
            role TEXT NOT NULL CHECK (role IN ('user', 'assistant', 'system')),
            content_enc BLOB NOT NULL,
            citations_json TEXT NULL,
            actions_json TEXT NULL,
            metadata_json TEXT NULL,
            created_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS ai_provider_secrets (
            provider_id TEXT PRIMARY KEY CHECK (provider_id IN ('gemini', 'openaiCompat')),
            encrypted_key BLOB NOT NULL,
            key_hint TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS notebooks (
            id TEXT PRIMARY KEY,
            title TEXT NOT NULL,
            emoji TEXT NOT NULL DEFAULT '📘',
            cover_image_path TEXT NULL,
            color_accent TEXT NULL,
            pinned INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS notebook_sources (
            id TEXT PRIMARY KEY,
            notebook_id TEXT NOT NULL REFERENCES notebooks(id) ON DELETE CASCADE,
            kind TEXT NOT NULL CHECK (kind IN ('file', 'note', 'link')),
            title TEXT NOT NULL,
            file_path TEXT NULL,
            file_size INTEGER NOT NULL DEFAULT 0,
            file_ext TEXT NULL,
            url TEXT NULL,
            content_enc BLOB NULL,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS idx_calendar_events_start_at ON calendar_events(start_at);
        CREATE INDEX IF NOT EXISTS idx_calendar_events_external_uid ON calendar_events(external_uid);
        CREATE INDEX IF NOT EXISTS idx_clipboard_history_created_at ON clipboard_history(created_at DESC);
        CREATE INDEX IF NOT EXISTS idx_pomodoro_sessions_started_at ON pomodoro_sessions(started_at);
        CREATE INDEX IF NOT EXISTS idx_ai_sessions_updated_at ON ai_sessions(pinned DESC, updated_at DESC);
        CREATE INDEX IF NOT EXISTS idx_ai_messages_session_created ON ai_messages(session_id, created_at ASC);
        CREATE INDEX IF NOT EXISTS idx_notebooks_updated_at ON notebooks(pinned DESC, updated_at DESC);
        CREATE INDEX IF NOT EXISTS idx_notebook_sources_notebook ON notebook_sources(notebook_id, updated_at DESC);

        PRAGMA user_version = 3;
        """;

    /// <summary>
    /// Opens the SQLite database at <paramref name="dbPath"/>, enables WAL mode and foreign keys,
    /// and idempotently applies the Phase 1 schema.
    /// </summary>
    public static async Task<SqliteConnection> InitializeAsync(
        string dbPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dbPath);

        if (!IsInMemoryDataSource(dbPath))
        {
            string? parentDir = Path.GetDirectoryName(Path.GetFullPath(dbPath));
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }
        }

        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();

        SqliteConnection connection = new(connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            await ExecuteNonQueryAsync(connection, "PRAGMA journal_mode=WAL;", cancellationToken).ConfigureAwait(false);
            await ExecuteNonQueryAsync(connection, "PRAGMA foreign_keys=ON;", cancellationToken).ConfigureAwait(false);
            await ExecuteNonQueryAsync(connection, SchemaSql, cancellationToken).ConfigureAwait(false);

            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Lists all user-defined table names in the connected SQLite database.
    /// </summary>
    public static async Task<IReadOnlyList<string>> ListTableNamesAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        List<string> tables = [];
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT name
            FROM sqlite_master
            WHERE type = 'table' AND name NOT LIKE 'sqlite_%'
            ORDER BY name;
            """;

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            tables.Add(reader.GetString(0));
        }

        return tables;
    }

    private static async Task ExecuteNonQueryAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static bool IsInMemoryDataSource(string dbPath) =>
        string.Equals(dbPath, ":memory:", StringComparison.OrdinalIgnoreCase) ||
        dbPath.StartsWith("file::memory:", StringComparison.OrdinalIgnoreCase);
}
