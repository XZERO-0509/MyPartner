using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;
using MyPartner.Core.Security;
using MyPartner.Core.Storage;

namespace MyPartner.Core.Repositories;

/// <summary>
/// Manages NotebookLM-style topic notebooks and their grouped sources (local file references,
/// DPAPI-encrypted Markdown notes, and verified external web links).
/// </summary>
public sealed class NotebookRepository
{
    private readonly SqliteConnection _connection;

    public NotebookRepository(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _connection = connection;
    }

    public async Task<NotebookSummary> CreateNotebookAsync(
        string title,
        string? emoji = null,
        string? coverImageDataUrl = null,
        string? colorAccent = null,
        bool pinned = false,
        CancellationToken cancellationToken = default)
    {
        string id = Guid.NewGuid().ToString("N");
        string cleanTitle = NormalizeNotebookTitle(title);
        string cleanEmoji = NormalizeEmoji(emoji);
        string? cleanCover = NormalizeCover(coverImageDataUrl);
        string? cleanAccent = string.IsNullOrWhiteSpace(colorAccent) ? null : colorAccent.Trim();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string nowText = FormatIsoUtc(now);

        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO notebooks (id, title, emoji, cover_image_path, color_accent, pinned, created_at, updated_at)
            VALUES (@id, @title, @emoji, @cover, @accent, @pinned, @created_at, @updated_at);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@title", cleanTitle);
        cmd.Parameters.AddWithValue("@emoji", cleanEmoji);
        cmd.Parameters.AddWithValue("@cover", (object?)cleanCover ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@accent", (object?)cleanAccent ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@pinned", pinned ? 1 : 0);
        cmd.Parameters.AddWithValue("@created_at", nowText);
        cmd.Parameters.AddWithValue("@updated_at", nowText);

        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return new NotebookSummary(id, cleanTitle, cleanEmoji, cleanCover, cleanAccent, pinned, SourceCount: 0, now, now);
    }

    public async Task<IReadOnlyList<NotebookSummary>> ListNotebooksAsync(
        int limit = 200,
        CancellationToken cancellationToken = default)
    {
        int clampedLimit = Math.Clamp(limit, 1, 500);
        List<NotebookSummary> results = [];

        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT n.id, n.title, n.emoji, n.cover_image_path, n.color_accent, n.pinned,
                   (SELECT COUNT(*) FROM notebook_sources s WHERE s.notebook_id = n.id) AS source_count,
                   n.created_at, n.updated_at
            FROM notebooks n
            ORDER BY n.pinned DESC, n.updated_at DESC
            LIMIT @limit;
            """;
        cmd.Parameters.AddWithValue("@limit", clampedLimit);

        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadNotebookSummary(reader));
        }

        return results;
    }

    public async Task<NotebookSummary?> GetNotebookSummaryAsync(
        string notebookId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(notebookId))
        {
            return null;
        }

        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT n.id, n.title, n.emoji, n.cover_image_path, n.color_accent, n.pinned,
                   (SELECT COUNT(*) FROM notebook_sources s WHERE s.notebook_id = n.id) AS source_count,
                   n.created_at, n.updated_at
            FROM notebooks n
            WHERE n.id = @id;
            """;
        cmd.Parameters.AddWithValue("@id", notebookId.Trim());

        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadNotebookSummary(reader)
            : null;
    }

    public async Task<NotebookDetail?> GetNotebookDetailAsync(
        string notebookId,
        CancellationToken cancellationToken = default)
    {
        NotebookSummary? summary = await GetNotebookSummaryAsync(notebookId, cancellationToken).ConfigureAwait(false);
        if (summary is null)
        {
            return null;
        }

        List<NotebookSourceRecord> sources = [];
        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, notebook_id, kind, title, file_path, file_size, file_ext, url, content_enc, created_at, updated_at
            FROM notebook_sources
            WHERE notebook_id = @notebook_id
            ORDER BY updated_at DESC;
            """;
        cmd.Parameters.AddWithValue("@notebook_id", summary.Id);

        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            sources.Add(ReadSourceRecord(reader));
        }

        return new NotebookDetail(summary, sources);
    }

    public async Task<NotebookSummary?> UpdateNotebookAsync(
        string notebookId,
        string? title = null,
        string? emoji = null,
        string? coverImageDataUrl = null,
        bool clearCover = false,
        string? colorAccent = null,
        bool? pinned = null,
        CancellationToken cancellationToken = default)
    {
        NotebookSummary? existing = await GetNotebookSummaryAsync(notebookId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return null;
        }

        string nextTitle = title is not null ? NormalizeNotebookTitle(title) : existing.Title;
        string nextEmoji = emoji is not null ? NormalizeEmoji(emoji) : existing.Emoji;
        string? nextCover = clearCover
            ? null
            : (coverImageDataUrl is not null ? NormalizeCover(coverImageDataUrl) : existing.CoverImageDataUrl);
        string? nextAccent = colorAccent is not null
            ? (string.IsNullOrWhiteSpace(colorAccent) ? null : colorAccent.Trim())
            : existing.ColorAccent;
        bool nextPinned = pinned ?? existing.Pinned;
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = """
            UPDATE notebooks
            SET title = @title,
                emoji = @emoji,
                cover_image_path = @cover,
                color_accent = @accent,
                pinned = @pinned,
                updated_at = @updated_at
            WHERE id = @id;
            """;
        cmd.Parameters.AddWithValue("@title", nextTitle);
        cmd.Parameters.AddWithValue("@emoji", nextEmoji);
        cmd.Parameters.AddWithValue("@cover", (object?)nextCover ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@accent", (object?)nextAccent ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@pinned", nextPinned ? 1 : 0);
        cmd.Parameters.AddWithValue("@updated_at", FormatIsoUtc(now));
        cmd.Parameters.AddWithValue("@id", existing.Id);

        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return existing with
        {
            Title = nextTitle,
            Emoji = nextEmoji,
            CoverImageDataUrl = nextCover,
            ColorAccent = nextAccent,
            Pinned = nextPinned,
            UpdatedAt = now,
        };
    }

    public async Task<bool> DeleteNotebookAsync(string notebookId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(notebookId))
        {
            return false;
        }

        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = "DELETE FROM notebooks WHERE id = @id;";
        cmd.Parameters.AddWithValue("@id", notebookId.Trim());
        return await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    public async Task<NotebookSourceRecord> AddFileSourceAsync(
        string notebookId,
        string filePath,
        string displayTitle,
        long fileSize,
        string? fileExt,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(notebookId);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        string cleanTitle = NormalizeSourceTitle(displayTitle, Path.GetFileName(filePath));
        string? cleanExt = string.IsNullOrWhiteSpace(fileExt)
            ? null
            : fileExt.Trim().TrimStart('.').ToUpperInvariant();

        return await InsertSourceAsync(
            notebookId.Trim(),
            kind: "file",
            title: cleanTitle,
            filePath: filePath.Trim(),
            fileSize: Math.Max(0, fileSize),
            fileExt: cleanExt,
            url: null,
            noteContent: null,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<NotebookSourceRecord> AddNoteSourceAsync(
        string notebookId,
        string title,
        string content,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(notebookId);

        string cleanTitle = NormalizeSourceTitle(title, "Catatan Topik");
        return await InsertSourceAsync(
            notebookId.Trim(),
            kind: "note",
            title: cleanTitle,
            filePath: null,
            fileSize: 0,
            fileExt: "NOTE",
            url: null,
            noteContent: content ?? string.Empty,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<NotebookSourceRecord> AddLinkSourceAsync(
        string notebookId,
        string title,
        string url,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(notebookId);
        if (!BridgeSecurityGuard.IsAllowedExternalLink(url))
        {
            throw new ArgumentException("Link URL must use http or https with a valid host.", nameof(url));
        }

        string trimmedUrl = url.Trim();
        string cleanTitle = NormalizeSourceTitle(title, trimmedUrl);
        return await InsertSourceAsync(
            notebookId.Trim(),
            kind: "link",
            title: cleanTitle,
            filePath: null,
            fileSize: 0,
            fileExt: "LINK",
            url: trimmedUrl,
            noteContent: null,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<NotebookSourceRecord?> UpdateNoteSourceAsync(
        string sourceId,
        string? title,
        string? content,
        CancellationToken cancellationToken = default)
    {
        NotebookSourceRecord? existing = await GetSourceByIdAsync(sourceId, cancellationToken).ConfigureAwait(false);
        if (existing is null || !string.Equals(existing.Kind, "note", StringComparison.Ordinal))
        {
            return null;
        }

        string nextTitle = title is not null ? NormalizeSourceTitle(title, existing.Title) : existing.Title;
        string nextContent = content ?? existing.NoteContent ?? string.Empty;
        byte[] cipher = DpapiProtector.ProtectText(nextContent);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string nowText = FormatIsoUtc(now);

        await using var tx = (SqliteTransaction)await _connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using (SqliteCommand cmd = _connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    UPDATE notebook_sources
                    SET title = @title,
                        content_enc = @content_enc,
                        updated_at = @updated_at
                    WHERE id = @id;
                    """;
                cmd.Parameters.AddWithValue("@title", nextTitle);
                cmd.Parameters.AddWithValue("@content_enc", cipher);
                cmd.Parameters.AddWithValue("@updated_at", nowText);
                cmd.Parameters.AddWithValue("@id", existing.Id);
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await TouchNotebookUpdatedAtAsync(tx, existing.NotebookId, nowText, cancellationToken).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return existing with { Title = nextTitle, NoteContent = nextContent, UpdatedAt = now };
    }

    public async Task<NotebookSourceRecord?> GetSourceByIdAsync(
        string sourceId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceId))
        {
            return null;
        }

        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, notebook_id, kind, title, file_path, file_size, file_ext, url, content_enc, created_at, updated_at
            FROM notebook_sources
            WHERE id = @id;
            """;
        cmd.Parameters.AddWithValue("@id", sourceId.Trim());

        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadSourceRecord(reader)
            : null;
    }

    public async Task<bool> DeleteSourceAsync(string sourceId, CancellationToken cancellationToken = default)
    {
        NotebookSourceRecord? existing = await GetSourceByIdAsync(sourceId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return false;
        }

        string nowText = FormatIsoUtc(DateTimeOffset.UtcNow);
        await using var tx = (SqliteTransaction)await _connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using (SqliteCommand cmd = _connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM notebook_sources WHERE id = @id;";
                cmd.Parameters.AddWithValue("@id", existing.Id);
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await TouchNotebookUpdatedAtAsync(tx, existing.NotebookId, nowText, cancellationToken).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<NotebookSourceRecord> InsertSourceAsync(
        string notebookId,
        string kind,
        string title,
        string? filePath,
        long fileSize,
        string? fileExt,
        string? url,
        string? noteContent,
        CancellationToken cancellationToken)
    {
        NotebookSummary? parent = await GetNotebookSummaryAsync(notebookId, cancellationToken).ConfigureAwait(false)
            ?? throw new ArgumentException($"Notebook '{notebookId}' not found.", nameof(notebookId));

        string id = Guid.NewGuid().ToString("N");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string nowText = FormatIsoUtc(now);
        byte[]? cipher = noteContent is not null ? DpapiProtector.ProtectText(noteContent) : null;

        await using var tx = (SqliteTransaction)await _connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using (SqliteCommand cmd = _connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO notebook_sources (id, notebook_id, kind, title, file_path, file_size, file_ext, url, content_enc, created_at, updated_at)
                    VALUES (@id, @notebook_id, @kind, @title, @file_path, @file_size, @file_ext, @url, @content_enc, @created_at, @updated_at);
                    """;
                cmd.Parameters.AddWithValue("@id", id);
                cmd.Parameters.AddWithValue("@notebook_id", parent.Id);
                cmd.Parameters.AddWithValue("@kind", kind);
                cmd.Parameters.AddWithValue("@title", title);
                cmd.Parameters.AddWithValue("@file_path", (object?)filePath ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@file_size", fileSize);
                cmd.Parameters.AddWithValue("@file_ext", (object?)fileExt ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@url", (object?)url ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@content_enc", (object?)cipher ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@created_at", nowText);
                cmd.Parameters.AddWithValue("@updated_at", nowText);
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await TouchNotebookUpdatedAtAsync(tx, parent.Id, nowText, cancellationToken).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return new NotebookSourceRecord(
            id,
            parent.Id,
            kind,
            title,
            filePath,
            fileSize,
            fileExt,
            url,
            noteContent,
            now,
            now);
    }

    private async Task TouchNotebookUpdatedAtAsync(
        SqliteTransaction tx,
        string notebookId,
        string updatedAtIso,
        CancellationToken cancellationToken)
    {
        await using SqliteCommand cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE notebooks SET updated_at = @updated_at WHERE id = @id;";
        cmd.Parameters.AddWithValue("@updated_at", updatedAtIso);
        cmd.Parameters.AddWithValue("@id", notebookId);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static NotebookSummary ReadNotebookSummary(SqliteDataReader reader) =>
        new(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.GetInt64(5) != 0,
            reader.GetInt32(6),
            ParseIso(reader.GetString(7)),
            ParseIso(reader.GetString(8)));

    private static NotebookSourceRecord ReadSourceRecord(SqliteDataReader reader)
    {
        string? noteContent = null;
        if (!reader.IsDBNull(8))
        {
            byte[] cipher = (byte[])reader[8];
            noteContent = DpapiProtector.UnprotectText(cipher);
        }

        return new NotebookSourceRecord(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.GetInt64(5),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetString(7),
            noteContent,
            ParseIso(reader.GetString(9)),
            ParseIso(reader.GetString(10)));
    }

    private static string NormalizeNotebookTitle(string? title)
    {
        string trimmed = (title ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return "Notebook tanpa judul";
        }

        return trimmed.Length > 120 ? trimmed[..120] : trimmed;
    }

    private static string NormalizeEmoji(string? emoji)
    {
        string trimmed = (emoji ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return "📘";
        }

        return trimmed.Length > 8 ? trimmed[..8] : trimmed;
    }

    private static string? NormalizeCover(string? coverDataUrl)
    {
        if (string.IsNullOrWhiteSpace(coverDataUrl))
        {
            return null;
        }

        string trimmed = coverDataUrl.Trim();
        if (trimmed.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) && trimmed.Length <= 1_500_000)
        {
            return trimmed;
        }

        return null;
    }

    private static string NormalizeSourceTitle(string? title, string fallback)
    {
        string trimmed = (title ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            trimmed = fallback.Trim();
        }

        return trimmed.Length > 140 ? trimmed[..140] : trimmed;
    }

    private static string FormatIsoUtc(DateTimeOffset dt) =>
        dt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseIso(string text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset dt)
            ? dt
            : DateTimeOffset.UtcNow;
}
