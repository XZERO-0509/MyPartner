using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MyPartner.Core.Repositories;

/// <summary>
/// Persists application configuration values as JSON in the <c>settings</c> SQLite table.
/// </summary>
public sealed class SettingsRepository
{
    public const int MaxKeyLength = 128;
    public const int MaxValueJsonBytes = 16_384;

    private readonly SqliteConnection _connection;

    public SettingsRepository(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _connection = connection;
    }

    /// <summary>
    /// Returns all persisted settings keyed by setting name.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, JsonElement>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        Dictionary<string, JsonElement> results = new(StringComparer.Ordinal);
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT key, value_json
            FROM settings
            ORDER BY key ASC;
            """;

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            string key = reader.GetString(0);
            string rawJson = reader.GetString(1);
            using JsonDocument doc = JsonDocument.Parse(rawJson);
            results[key] = doc.RootElement.Clone();
        }

        return results;
    }

    /// <summary>
    /// Returns a single setting value by key, or <see langword="null"/> if not found.
    /// </summary>
    public async Task<JsonElement?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT value_json
            FROM settings
            WHERE key = @key;
            """;
        command.Parameters.AddWithValue("@key", key);

        object? scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (scalar is not string rawJson)
        {
            return null;
        }

        using JsonDocument doc = JsonDocument.Parse(rawJson);
        return doc.RootElement.Clone();
    }

    /// <summary>
    /// Inserts or updates a setting JSON value under <paramref name="key"/>.
    /// </summary>
    public Task SetAsync(string key, JsonElement value, CancellationToken cancellationToken = default) =>
        SetCoreAsync(key, value, transaction: null, cancellationToken);

    internal async Task SetCoreAsync(
        string key,
        JsonElement value,
        SqliteTransaction? transaction,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (key.Length > MaxKeyLength)
        {
            throw new ArgumentException($"Setting key exceeds {MaxKeyLength} characters.", nameof(key));
        }

        string rawJson = value.GetRawText();
        if (Encoding.UTF8.GetByteCount(rawJson) > MaxValueJsonBytes)
        {
            throw new ArgumentException($"Setting value JSON exceeds {MaxValueJsonBytes} bytes.", nameof(value));
        }

        await using SqliteCommand command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO settings (key, value_json, updated_at)
            VALUES (@key, @valueJson, @updatedAt)
            ON CONFLICT(key) DO UPDATE SET
                value_json = excluded.value_json,
                updated_at = excluded.updated_at;
            """;
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@valueJson", rawJson);
        command.Parameters.AddWithValue("@updatedAt", SqliteTimestamp.FormatUtc(DateTimeOffset.UtcNow));

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes a setting by key.
    /// </summary>
    public async Task<bool> DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "DELETE FROM settings WHERE key = @key;";
        command.Parameters.AddWithValue("@key", key);

        int affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return affected > 0;
    }
}
