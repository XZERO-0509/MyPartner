using System.IO;
using Microsoft.Data.Sqlite;
using MyPartner.Core.Security;
using MyPartner.Core.Storage;

namespace MyPartner.Core.Repositories;

/// <summary>
/// Manages File Shelf local file references and DPAPI-encrypted Clipboard History entries.
/// </summary>
public sealed class ShelfClipboardRepository
{
    private readonly SqliteConnection _connection;
    private string? _clipboardImagesDir;

    public ShelfClipboardRepository(SqliteConnection connection, string? clipboardImagesDir = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _connection = connection;
        _clipboardImagesDir = string.IsNullOrWhiteSpace(clipboardImagesDir)
            ? null
            : Path.GetFullPath(clipboardImagesDir);
    }

    // ---------------- File Shelf ----------------

    /// <summary>
    /// Validates and pins a local file reference to the File Shelf.
    /// Rejects UNC paths, traversal segments, and URI schemes via <see cref="FilePathValidator"/>.
    /// </summary>
    public async Task<FileShelfItem> AddShelfItemAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        PathValidationResult validation = FilePathValidator.ValidateLocalPath(path);
        if (!validation.IsValid)
        {
            throw new ArgumentException(validation.RejectionReason ?? "Invalid local file path.", nameof(path));
        }

        string canonicalPath = validation.CanonicalPath;
        string displayName = Path.GetFileName(canonicalPath);
        if (string.IsNullOrEmpty(displayName))
        {
            displayName = canonicalPath;
        }

        long fileSize = File.Exists(canonicalPath) ? new FileInfo(canonicalPath).Length : 0L;
        DateTimeOffset addedAt = DateTimeOffset.UtcNow;

        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            INSERT INTO file_shelf_items (file_path, display_name, file_size, added_at)
            VALUES (@filePath, @displayName, @fileSize, @addedAt);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("@filePath", canonicalPath);
        command.Parameters.AddWithValue("@displayName", displayName);
        command.Parameters.AddWithValue("@fileSize", fileSize);
        command.Parameters.AddWithValue("@addedAt", SqliteTimestamp.FormatUtc(addedAt));

        long id = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        return new FileShelfItem(id, canonicalPath, displayName, fileSize, addedAt);
    }

    /// <summary>
    /// Looks up a File Shelf item strictly by its SQLite primary key ID.
    /// </summary>
    public async Task<FileShelfItem?> GetShelfItemByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, file_path, display_name, file_size, added_at
            FROM file_shelf_items
            WHERE id = @id;
            """;
        command.Parameters.AddWithValue("@id", id);

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadShelfItem(reader)
            : null;
    }

    /// <summary>
    /// Lists all File Shelf items ordered most recently added first.
    /// </summary>
    public async Task<IReadOnlyList<FileShelfItem>> ListShelfItemsAsync(CancellationToken cancellationToken = default)
    {
        List<FileShelfItem> items = [];
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, file_path, display_name, file_size, added_at
            FROM file_shelf_items
            ORDER BY added_at DESC, id DESC;
            """;

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(ReadShelfItem(reader));
        }

        return items;
    }

    /// <summary>
    /// Removes a File Shelf item reference by ID without touching the backing file on disk.
    /// </summary>
    public async Task<bool> RemoveShelfItemAsync(long id, CancellationToken cancellationToken = default)
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "DELETE FROM file_shelf_items WHERE id = @id;";
        command.Parameters.AddWithValue("@id", id);

        int affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return affected > 0;
    }

    // ---------------- Clipboard History ----------------

    /// <summary>
    /// Encrypts and records a clipboard text snippet, skipping empty strings and consecutive duplicates
    /// of the most recent entry, and pruning unpinned entries beyond <paramref name="maxUnpinned"/>.
    /// Returns <see langword="null"/> when skipped.
    /// </summary>
    public async Task<ClipboardEntry?> AddClipboardTextAsync(
        string text,
        int maxUnpinned = 20,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (maxUnpinned < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxUnpinned), "Retention cap cannot be negative.");
        }

        if (text.Length == 0)
        {
            return null;
        }

        List<string> orphanFilesToDelete = [];
        ClipboardEntry? createdEntry;

        await using SqliteTransaction tx = (SqliteTransaction)await _connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        ClipboardEntry? latest = await GetLatestClipboardEntryAsync(tx, cancellationToken).ConfigureAwait(false);
        if (latest is not null &&
            latest.ContentType == "text" &&
            string.Equals(latest.TextContent, text, StringComparison.Ordinal))
        {
            await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }

        byte[] cipherBytes = DpapiProtector.ProtectText(text);
        DateTimeOffset createdAt = DateTimeOffset.UtcNow;

        await using (SqliteCommand insertCmd = _connection.CreateCommand())
        {
            insertCmd.Transaction = tx;
            insertCmd.CommandText = """
                INSERT INTO clipboard_history (content_type, text_content, image_path, pinned, created_at)
                VALUES ('text', @textContent, NULL, 0, @createdAt);
                SELECT last_insert_rowid();
                """;
            insertCmd.Parameters.AddWithValue("@textContent", cipherBytes);
            insertCmd.Parameters.AddWithValue("@createdAt", SqliteTimestamp.FormatUtc(createdAt));

            long id = Convert.ToInt64(await insertCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
            createdEntry = new ClipboardEntry(id, "text", text, null, false, createdAt);
        }

        await PruneUnpinnedAsync(tx, maxUnpinned, orphanFilesToDelete, cancellationToken).ConfigureAwait(false);
        EnsureImagesDirIfOrphansExist(_clipboardImagesDir, orphanFilesToDelete);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        DeleteOrphanImageFiles(_clipboardImagesDir, orphanFilesToDelete);
        return createdEntry;
    }

    /// <summary>
    /// Encrypts a clipboard PNG payload onto disk inside <paramref name="imagesDir"/> with DPAPI,
    /// skips consecutive identical image entries, and prunes unpinned entries beyond <paramref name="maxUnpinned"/>
    /// along with deleting orphaned image files. Returns <see langword="null"/> when skipped.
    /// </summary>
    public async Task<ClipboardEntry?> AddClipboardImageAsync(
        byte[] pngBytes,
        string imagesDir,
        int maxUnpinned = 20,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pngBytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(imagesDir);
        if (maxUnpinned < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxUnpinned), "Retention cap cannot be negative.");
        }

        if (pngBytes.Length == 0)
        {
            return null;
        }

        string normalizedImagesDir = Path.GetFullPath(imagesDir);
        Directory.CreateDirectory(normalizedImagesDir);
        _clipboardImagesDir ??= normalizedImagesDir;

        string fileName = $"clip-{Guid.NewGuid():N}.png.dpapi";
        string fullFilePath = Path.Combine(normalizedImagesDir, fileName);
        List<string> orphanFilesToDelete = [];
        bool fileWritten = false;

        try
        {
            await using SqliteTransaction tx = (SqliteTransaction)await _connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            ClipboardEntry? latest = await GetLatestClipboardEntryAsync(tx, cancellationToken).ConfigureAwait(false);
            if (latest is not null &&
                latest.ContentType == "image" &&
                !string.IsNullOrWhiteSpace(latest.ImagePath))
            {
                byte[]? latestPlain = await TryReadImageBytesInternalAsync(latest.ImagePath, normalizedImagesDir, cancellationToken).ConfigureAwait(false);
                if (latestPlain is not null && latestPlain.AsSpan().SequenceEqual(pngBytes))
                {
                    await tx.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    return null;
                }
            }

            byte[] encryptedImage = DpapiProtector.ProtectBytes(pngBytes);
            await File.WriteAllBytesAsync(fullFilePath, encryptedImage, cancellationToken).ConfigureAwait(false);
            fileWritten = true;

            DateTimeOffset createdAt = DateTimeOffset.UtcNow;
            long id;
            await using (SqliteCommand insertCmd = _connection.CreateCommand())
            {
                insertCmd.Transaction = tx;
                insertCmd.CommandText = """
                    INSERT INTO clipboard_history (content_type, text_content, image_path, pinned, created_at)
                    VALUES ('image', NULL, @imagePath, 0, @createdAt);
                    SELECT last_insert_rowid();
                    """;
                insertCmd.Parameters.AddWithValue("@imagePath", fileName);
                insertCmd.Parameters.AddWithValue("@createdAt", SqliteTimestamp.FormatUtc(createdAt));

                id = Convert.ToInt64(await insertCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
            }

            await PruneUnpinnedAsync(tx, maxUnpinned, orphanFilesToDelete, cancellationToken).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

            DeleteOrphanImageFiles(normalizedImagesDir, orphanFilesToDelete);
            return new ClipboardEntry(id, "image", null, fileName, false, createdAt);
        }
        catch
        {
            if (fileWritten)
            {
                TryDeleteFileQuietly(fullFilePath);
            }

            throw;
        }
    }

    /// <summary>
    /// Reads and DPAPI-decrypts the stored PNG bytes for an image clipboard entry.
    /// </summary>
    public async Task<byte[]?> ReadClipboardImageBytesAsync(
        long id,
        string imagesDir,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagesDir);

        ClipboardEntry? entry = await GetClipboardEntryAsync(id, cancellationToken).ConfigureAwait(false);
        if (entry is null || entry.ContentType != "image" || string.IsNullOrWhiteSpace(entry.ImagePath))
        {
            return null;
        }

        return await TryReadImageBytesInternalAsync(entry.ImagePath, Path.GetFullPath(imagesDir), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Lists clipboard history entries with pinned entries first, then newest first.
    /// </summary>
    public async Task<IReadOnlyList<ClipboardEntry>> ListClipboardEntriesAsync(CancellationToken cancellationToken = default)
    {
        List<ClipboardEntry> entries = [];
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, content_type, text_content, image_path, pinned, created_at
            FROM clipboard_history
            ORDER BY pinned DESC, id DESC;
            """;

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            entries.Add(ReadClipboardEntry(reader));
        }

        return entries;
    }

    /// <summary>
    /// Gets a single clipboard entry by ID.
    /// </summary>
    public async Task<ClipboardEntry?> GetClipboardEntryAsync(long id, CancellationToken cancellationToken = default)
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, content_type, text_content, image_path, pinned, created_at
            FROM clipboard_history
            WHERE id = @id;
            """;
        command.Parameters.AddWithValue("@id", id);

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadClipboardEntry(reader)
            : null;
    }

    /// <summary>
    /// Toggles the pinned state of a clipboard history entry.
    /// </summary>
    public async Task<ClipboardEntry?> ToggleClipboardPinAsync(long id, CancellationToken cancellationToken = default)
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            UPDATE clipboard_history
            SET pinned = CASE WHEN pinned = 0 THEN 1 ELSE 0 END
            WHERE id = @id;
            """;
        command.Parameters.AddWithValue("@id", id);

        int affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return affected == 0 ? null : await GetClipboardEntryAsync(id, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes a single clipboard entry by ID and cleans up its orphaned encrypted image file if applicable.
    /// </summary>
    public async Task<bool> DeleteClipboardEntryAsync(
        long id,
        string? imagesDir = null,
        CancellationToken cancellationToken = default)
    {
        ClipboardEntry? existing = await GetClipboardEntryAsync(id, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return false;
        }

        string? targetImagesDir = string.IsNullOrWhiteSpace(imagesDir) ? _clipboardImagesDir : imagesDir;
        if (!string.IsNullOrWhiteSpace(existing.ImagePath))
        {
            EnsureImagesDirIfOrphansExist(targetImagesDir, [existing.ImagePath]);
        }

        await using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "DELETE FROM clipboard_history WHERE id = @id;";
        command.Parameters.AddWithValue("@id", id);

        int affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affected > 0 && !string.IsNullOrWhiteSpace(existing.ImagePath))
        {
            DeleteOrphanImageFiles(targetImagesDir, [existing.ImagePath]);
        }

        return affected > 0;
    }

    /// <summary>
    /// Deletes all unpinned clipboard history entries and their associated encrypted image files,
    /// preserving pinned entries.
    /// </summary>
    public async Task<int> ClearUnpinnedClipboardAsync(
        string? imagesDir = null,
        CancellationToken cancellationToken = default)
    {
        List<string> orphanFilesToDelete = [];
        int deleted;
        string? targetImagesDir = string.IsNullOrWhiteSpace(imagesDir) ? _clipboardImagesDir : imagesDir;

        await using SqliteTransaction tx = (SqliteTransaction)await _connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (SqliteCommand selectCmd = _connection.CreateCommand())
        {
            selectCmd.Transaction = tx;
            selectCmd.CommandText = """
                SELECT image_path
                FROM clipboard_history
                WHERE pinned = 0 AND image_path IS NOT NULL;
                """;
            await using SqliteDataReader reader = await selectCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                string imagePath = reader.GetString(0);
                if (!string.IsNullOrWhiteSpace(imagePath))
                {
                    orphanFilesToDelete.Add(imagePath);
                }
            }
        }

        EnsureImagesDirIfOrphansExist(targetImagesDir, orphanFilesToDelete);

        await using (SqliteCommand deleteCmd = _connection.CreateCommand())
        {
            deleteCmd.Transaction = tx;
            deleteCmd.CommandText = "DELETE FROM clipboard_history WHERE pinned = 0;";
            deleted = await deleteCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        DeleteOrphanImageFiles(targetImagesDir, orphanFilesToDelete);
        return deleted;
    }

    private async Task<ClipboardEntry?> GetLatestClipboardEntryAsync(
        SqliteTransaction tx,
        CancellationToken cancellationToken)
    {
        await using SqliteCommand command = _connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            SELECT id, content_type, text_content, image_path, pinned, created_at
            FROM clipboard_history
            ORDER BY id DESC
            LIMIT 1;
            """;

        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadClipboardEntry(reader)
            : null;
    }

    private async Task PruneUnpinnedAsync(
        SqliteTransaction tx,
        int maxUnpinned,
        List<string> orphanFilesToDelete,
        CancellationToken cancellationToken)
    {
        List<long> idsToDelete = [];
        await using (SqliteCommand selectOldCmd = _connection.CreateCommand())
        {
            selectOldCmd.Transaction = tx;
            selectOldCmd.CommandText = """
                SELECT id, image_path
                FROM clipboard_history
                WHERE pinned = 0
                ORDER BY id DESC
                LIMIT -1 OFFSET @maxUnpinned;
                """;
            selectOldCmd.Parameters.AddWithValue("@maxUnpinned", maxUnpinned);

            await using SqliteDataReader reader = await selectOldCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                idsToDelete.Add(reader.GetInt64(0));
                if (!reader.IsDBNull(1))
                {
                    string imagePath = reader.GetString(1);
                    if (!string.IsNullOrWhiteSpace(imagePath))
                    {
                        orphanFilesToDelete.Add(imagePath);
                    }
                }
            }
        }

        if (idsToDelete.Count == 0)
        {
            return;
        }

        await using SqliteCommand deleteCmd = _connection.CreateCommand();
        deleteCmd.Transaction = tx;
        deleteCmd.CommandText = "DELETE FROM clipboard_history WHERE id = @id;";
        SqliteParameter idParam = deleteCmd.CreateParameter();
        idParam.ParameterName = "@id";
        deleteCmd.Parameters.Add(idParam);

        foreach (long id in idsToDelete)
        {
            idParam.Value = id;
            await deleteCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<byte[]?> TryReadImageBytesInternalAsync(
        string imageFileName,
        string imagesDir,
        CancellationToken cancellationToken)
    {
        string? safePath = ResolveContainedFilePath(imagesDir, imageFileName);
        if (safePath is null || !File.Exists(safePath))
        {
            return null;
        }

        byte[] cipherBytes = await File.ReadAllBytesAsync(safePath, cancellationToken).ConfigureAwait(false);
        return DpapiProtector.UnprotectBytes(cipherBytes);
    }

    private static void EnsureImagesDirIfOrphansExist(string? imagesDir, IReadOnlyList<string> imageFileNames)
    {
        if (imageFileNames.Count > 0 && string.IsNullOrWhiteSpace(imagesDir))
        {
            throw new InvalidOperationException(
                "Clipboard images directory must be known before deleting or pruning clipboard image entries.");
        }
    }

    private static void DeleteOrphanImageFiles(string? imagesDir, IReadOnlyList<string> imageFileNames)
    {
        if (imageFileNames.Count == 0)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(imagesDir))
        {
            throw new InvalidOperationException(
                "Clipboard images directory must be known before deleting or pruning clipboard image entries.");
        }

        string normalizedDir = Path.GetFullPath(imagesDir);
        foreach (string fileName in imageFileNames)
        {
            string? safePath = ResolveContainedFilePath(normalizedDir, fileName);
            if (safePath is not null)
            {
                TryDeleteFileQuietly(safePath);
            }
        }
    }

    private static string? ResolveContainedFilePath(string baseDir, string relativeName)
    {
        if (string.IsNullOrWhiteSpace(relativeName) ||
            Path.GetFileName(relativeName) != relativeName)
        {
            return null;
        }

        string normalizedBase = Path.GetFullPath(baseDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string candidate = Path.GetFullPath(Path.Combine(normalizedBase, relativeName));
        return candidate.StartsWith(normalizedBase, StringComparison.OrdinalIgnoreCase)
            ? candidate
            : null;
    }

    private static void TryDeleteFileQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of orphaned image file.
        }
    }

    private static FileShelfItem ReadShelfItem(SqliteDataReader reader) =>
        new(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetInt64(3),
            SqliteTimestamp.Parse(reader.GetString(4)));

    private static ClipboardEntry ReadClipboardEntry(SqliteDataReader reader)
    {
        string contentType = reader.GetString(1);
        string? decryptedText = null;
        if (contentType == "text" && !reader.IsDBNull(2))
        {
            byte[] cipherBytes = (byte[])reader.GetValue(2);
            decryptedText = DpapiProtector.UnprotectText(cipherBytes);
        }

        string? imagePath = reader.IsDBNull(3) ? null : reader.GetString(3);
        return new ClipboardEntry(
            reader.GetInt64(0),
            contentType,
            decryptedText,
            imagePath,
            reader.GetInt32(4) != 0,
            SqliteTimestamp.Parse(reader.GetString(5)));
    }
}
