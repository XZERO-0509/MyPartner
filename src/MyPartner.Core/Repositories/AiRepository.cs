using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MyPartner.Core.Ai;
using MyPartner.Core.Storage;

namespace MyPartner.Core.Repositories;

/// <summary>
/// Stores and retrieves DPAPI-encrypted AI sessions, messages, and provider API keys in SQLite.
/// Raw secrets are isolated exclusively in <c>ai_provider_secrets</c> and never returned to UI callers.
/// </summary>
public sealed class AiRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly SqliteConnection _connection;

    public AiRepository(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _connection = connection;
    }

    public async Task<IReadOnlyList<AiSessionSummary>> ListSessionsAsync(
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        int clampedLimit = Math.Clamp(limit, 1, 500);
        List<AiSessionSummary> sessions = [];

        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, title, mode, provider_id, model_name, pinned, created_at, updated_at
            FROM ai_sessions
            ORDER BY pinned DESC, updated_at DESC
            LIMIT @limit;
            """;
        cmd.Parameters.AddWithValue("@limit", clampedLimit);

        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            sessions.Add(ReadSessionSummary(reader));
        }

        return sessions;
    }

    public async Task<AiSessionSummary> CreateSessionAsync(
        string title,
        string mode,
        string providerId,
        string modelName,
        bool pinned = false,
        CancellationToken cancellationToken = default)
    {
        string normalizedMode = NormalizeMode(mode);
        string safeTitle = NormalizeTitle(title);
        string id = Guid.NewGuid().ToString("N");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string nowText = FormatIsoUtc(now);

        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ai_sessions (id, title, mode, provider_id, model_name, pinned, created_at, updated_at)
            VALUES (@id, @title, @mode, @provider_id, @model_name, @pinned, @created_at, @updated_at);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@title", safeTitle);
        cmd.Parameters.AddWithValue("@mode", normalizedMode);
        cmd.Parameters.AddWithValue("@provider_id", providerId.Trim());
        cmd.Parameters.AddWithValue("@model_name", modelName.Trim());
        cmd.Parameters.AddWithValue("@pinned", pinned ? 1 : 0);
        cmd.Parameters.AddWithValue("@created_at", nowText);
        cmd.Parameters.AddWithValue("@updated_at", nowText);

        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return new AiSessionSummary(id, safeTitle, normalizedMode, providerId.Trim(), modelName.Trim(), pinned, now, now);
    }

    public async Task<AiSessionSummary?> GetSessionSummaryAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return null;
        }

        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, title, mode, provider_id, model_name, pinned, created_at, updated_at
            FROM ai_sessions
            WHERE id = @id;
            """;
        cmd.Parameters.AddWithValue("@id", sessionId.Trim());

        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadSessionSummary(reader)
            : null;
    }

    public async Task<AiSessionDetail?> GetSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        AiSessionSummary? summary = await GetSessionSummaryAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (summary is null)
        {
            return null;
        }

        List<AiMessageRecord> messages = [];
        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, session_id, role, content_enc, citations_json, actions_json, metadata_json, created_at
            FROM ai_messages
            WHERE session_id = @session_id
            ORDER BY created_at ASC;
            """;
        cmd.Parameters.AddWithValue("@session_id", summary.Id);

        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            byte[] cipher = (byte[])reader.GetValue(3);
            string plainContent = DpapiProtector.UnprotectText(cipher);

            IReadOnlyList<AiCitation> citations = DeserializeOrDefault<IReadOnlyList<AiCitation>>(
                reader.IsDBNull(4) ? null : reader.GetString(4),
                []);
            IReadOnlyList<AiProposedAction> actions = DeserializeOrDefault<IReadOnlyList<AiProposedAction>>(
                reader.IsDBNull(5) ? null : reader.GetString(5),
                []);
            AiMessageMetadata? metadata = DeserializeOrDefault<AiMessageMetadata?>(
                reader.IsDBNull(6) ? null : reader.GetString(6),
                null);

            messages.Add(new AiMessageRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                plainContent,
                citations,
                actions,
                metadata,
                ParseIso(reader.GetString(7))));
        }

        return new AiSessionDetail(summary, messages);
    }

    public async Task<AiMessageRecord> AppendMessageAsync(
        string sessionId,
        string role,
        string content,
        IReadOnlyList<AiCitation>? citations = null,
        IReadOnlyList<AiProposedAction>? proposedActions = null,
        AiMessageMetadata? metadata = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        string normalizedRole = role is "user" or "assistant" or "system"
            ? role
            : throw new ArgumentException($"Unsupported AI message role '{role}'.", nameof(role));

        string id = Guid.NewGuid().ToString("N");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string nowText = FormatIsoUtc(now);
        byte[] cipher = DpapiProtector.ProtectText(content ?? string.Empty);

        IReadOnlyList<AiCitation> safeCitations = citations ?? [];
        IReadOnlyList<AiProposedAction> safeActions = proposedActions ?? [];

        string? citationsJson = safeCitations.Count > 0 ? JsonSerializer.Serialize(safeCitations, JsonOptions) : null;
        string? actionsJson = safeActions.Count > 0 ? JsonSerializer.Serialize(safeActions, JsonOptions) : null;
        string? metadataJson = metadata is not null ? JsonSerializer.Serialize(metadata, JsonOptions) : null;

        await using var tx = (SqliteTransaction)await _connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using (SqliteCommand insertCmd = _connection.CreateCommand())
            {
                insertCmd.Transaction = tx;
                insertCmd.CommandText = """
                    INSERT INTO ai_messages (id, session_id, role, content_enc, citations_json, actions_json, metadata_json, created_at)
                    VALUES (@id, @session_id, @role, @content_enc, @citations_json, @actions_json, @metadata_json, @created_at);
                    """;
                insertCmd.Parameters.AddWithValue("@id", id);
                insertCmd.Parameters.AddWithValue("@session_id", sessionId.Trim());
                insertCmd.Parameters.AddWithValue("@role", normalizedRole);
                insertCmd.Parameters.AddWithValue("@content_enc", cipher);
                insertCmd.Parameters.AddWithValue("@citations_json", (object?)citationsJson ?? DBNull.Value);
                insertCmd.Parameters.AddWithValue("@actions_json", (object?)actionsJson ?? DBNull.Value);
                insertCmd.Parameters.AddWithValue("@metadata_json", (object?)metadataJson ?? DBNull.Value);
                insertCmd.Parameters.AddWithValue("@created_at", nowText);
                await insertCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (SqliteCommand updateSessionCmd = _connection.CreateCommand())
            {
                updateSessionCmd.Transaction = tx;
                updateSessionCmd.CommandText = """
                    UPDATE ai_sessions
                    SET updated_at = @updated_at,
                        provider_id = COALESCE(@provider_id, provider_id),
                        model_name = COALESCE(@model_name, model_name)
                    WHERE id = @session_id;
                    """;
                updateSessionCmd.Parameters.AddWithValue("@updated_at", nowText);
                updateSessionCmd.Parameters.AddWithValue("@provider_id", (object?)metadata?.ProviderId ?? DBNull.Value);
                updateSessionCmd.Parameters.AddWithValue("@model_name", (object?)metadata?.ModelName ?? DBNull.Value);
                updateSessionCmd.Parameters.AddWithValue("@session_id", sessionId.Trim());
                await updateSessionCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return new AiMessageRecord(
            id,
            sessionId.Trim(),
            normalizedRole,
            content ?? string.Empty,
            safeCitations,
            safeActions,
            metadata,
            now);
    }

    public async Task<AiSessionSummary?> UpdateSessionAsync(
        string sessionId,
        string? title = null,
        bool? pinned = null,
        CancellationToken cancellationToken = default)
    {
        AiSessionSummary? existing = await GetSessionSummaryAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return null;
        }

        string nextTitle = title is not null ? NormalizeTitle(title) : existing.Title;
        bool nextPinned = pinned ?? existing.Pinned;
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = """
            UPDATE ai_sessions
            SET title = @title,
                pinned = @pinned,
                updated_at = @updated_at
            WHERE id = @id;
            """;
        cmd.Parameters.AddWithValue("@title", nextTitle);
        cmd.Parameters.AddWithValue("@pinned", nextPinned ? 1 : 0);
        cmd.Parameters.AddWithValue("@updated_at", FormatIsoUtc(now));
        cmd.Parameters.AddWithValue("@id", existing.Id);

        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return existing with { Title = nextTitle, Pinned = nextPinned, UpdatedAt = now };
    }

    public async Task<bool> DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return false;
        }

        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = "DELETE FROM ai_sessions WHERE id = @id;";
        cmd.Parameters.AddWithValue("@id", sessionId.Trim());
        return await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    public async Task<AiProviderSecretInfo> SaveProviderSecretAsync(
        string providerId,
        string apiKey,
        CancellationToken cancellationToken = default)
    {
        string normalizedProvider = NormalizeSecretProviderId(providerId);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ArgumentException("API key cannot be empty.", nameof(apiKey));
        }

        string trimmedKey = apiKey.Trim();
        byte[] encrypted = DpapiProtector.ProtectText(trimmedKey);
        string hint = MaskSecretHint(trimmedKey);
        string now = FormatIsoUtc(DateTimeOffset.UtcNow);

        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ai_provider_secrets (provider_id, encrypted_key, key_hint, updated_at)
            VALUES (@provider_id, @encrypted_key, @key_hint, @updated_at)
            ON CONFLICT(provider_id) DO UPDATE SET
                encrypted_key = excluded.encrypted_key,
                key_hint = excluded.key_hint,
                updated_at = excluded.updated_at;
            """;
        cmd.Parameters.AddWithValue("@provider_id", normalizedProvider);
        cmd.Parameters.AddWithValue("@encrypted_key", encrypted);
        cmd.Parameters.AddWithValue("@key_hint", hint);
        cmd.Parameters.AddWithValue("@updated_at", now);

        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return new AiProviderSecretInfo(normalizedProvider, HasKey: true, KeyHint: hint);
    }

    public async Task<bool> DeleteProviderSecretAsync(string providerId, CancellationToken cancellationToken = default)
    {
        string normalizedProvider = NormalizeSecretProviderId(providerId);
        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = "DELETE FROM ai_provider_secrets WHERE provider_id = @provider_id;";
        cmd.Parameters.AddWithValue("@provider_id", normalizedProvider);
        return await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    public async Task<AiProviderSecretInfo> GetProviderSecretInfoAsync(
        string providerId,
        CancellationToken cancellationToken = default)
    {
        string normalizedProvider = NormalizeSecretProviderId(providerId);
        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT key_hint
            FROM ai_provider_secrets
            WHERE provider_id = @provider_id;
            """;
        cmd.Parameters.AddWithValue("@provider_id", normalizedProvider);

        object? scalar = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return scalar is string hint && !string.IsNullOrEmpty(hint)
            ? new AiProviderSecretInfo(normalizedProvider, HasKey: true, KeyHint: hint)
            : new AiProviderSecretInfo(normalizedProvider, HasKey: false, KeyHint: string.Empty);
    }

    public async Task<string?> GetDecryptedProviderSecretAsync(
        string providerId,
        CancellationToken cancellationToken = default)
    {
        string normalizedProvider = NormalizeSecretProviderId(providerId);
        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT encrypted_key
            FROM ai_provider_secrets
            WHERE provider_id = @provider_id;
            """;
        cmd.Parameters.AddWithValue("@provider_id", normalizedProvider);

        object? scalar = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (scalar is byte[] cipher && cipher.Length > 0)
        {
            return DpapiProtector.UnprotectText(cipher);
        }

        return null;
    }

    public static string MaskSecretHint(string rawKey)
    {
        string trimmed = rawKey.Trim();
        if (trimmed.Length < 6)
        {
            return "••••";
        }

        return $"••••{trimmed[^4..]}";
    }

    private static string NormalizeSecretProviderId(string providerId)
    {
        if (string.Equals(providerId, "gemini", StringComparison.Ordinal))
        {
            return "gemini";
        }

        if (string.Equals(providerId, "openaiCompat", StringComparison.Ordinal))
        {
            return "openaiCompat";
        }

        throw new ArgumentException($"Unsupported secret provider '{providerId}'.", nameof(providerId));
    }

    private static string NormalizeMode(string mode) =>
        mode is "chat" or "translate" or "document"
            ? mode
            : throw new ArgumentException($"Unsupported AI session mode '{mode}'.", nameof(mode));

    private static string NormalizeTitle(string? title)
    {
        string trimmed = (title ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return "Untitled Session";
        }

        return trimmed.Length > 120 ? trimmed[..120] : trimmed;
    }

    private static AiSessionSummary ReadSessionSummary(SqliteDataReader reader) =>
        new(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetInt64(5) != 0,
            ParseIso(reader.GetString(6)),
            ParseIso(reader.GetString(7)));

    private static T DeserializeOrDefault<T>(string? json, T fallback)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return fallback;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions) ?? fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    private static string FormatIsoUtc(DateTimeOffset dt) =>
        dt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseIso(string text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset dt)
            ? dt
            : DateTimeOffset.UtcNow;
}
