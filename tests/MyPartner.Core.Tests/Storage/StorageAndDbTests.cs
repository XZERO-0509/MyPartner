using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using MyPartner.Core.Storage;
using Xunit;

namespace MyPartner.Core.Tests.Storage;

public sealed class StorageAndDbTests : IDisposable
{
    private readonly List<string> _tempDirs = [];

    private string CreateTempDir()
    {
        string path = Path.Combine(Path.GetTempPath(), $"mp-test-{Guid.NewGuid():N}");
        _tempDirs.Add(path);
        return path;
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
                    // Best-effort cleanup of temp SQLite directories on Windows.
                }
            }
        }
    }

    [Fact]
    public void DpapiProtector_RoundTripsUnicodeAndRejectsTamperedCiphertext()
    {
        byte[] encrypted = DpapiProtector.ProtectText("rahasia catatan & OTP 🔐");
        Assert.NotEqual("rahasia catatan & OTP 🔐", Encoding.UTF8.GetString(encrypted));
        Assert.Equal("rahasia catatan & OTP 🔐", DpapiProtector.UnprotectText(encrypted));

        encrypted[^1] ^= 0xFF;
        Assert.ThrowsAny<CryptographicException>(() => DpapiProtector.UnprotectText(encrypted));
    }

    [Fact]
    public void DpapiProtector_ProtectBytes_RoundTripsAndRejectsTamperedCiphertext()
    {
        byte[] payload = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x42];
        byte[] encrypted = DpapiProtector.ProtectBytes(payload);
        Assert.NotEqual(payload, encrypted);
        Assert.Equal(payload, DpapiProtector.UnprotectBytes(encrypted));

        encrypted[0] ^= 0xFF;
        Assert.ThrowsAny<CryptographicException>(() => DpapiProtector.UnprotectBytes(encrypted));
    }

    [Fact]
    public void DpapiProtector_EmptyTextAndNullInputs_HandleEdgeCases()
    {
        byte[] encryptedEmpty = DpapiProtector.ProtectText(string.Empty);
        Assert.Equal(string.Empty, DpapiProtector.UnprotectText(encryptedEmpty));

        Assert.Throws<ArgumentNullException>(() => DpapiProtector.ProtectText(null!));
        Assert.Throws<ArgumentNullException>(() => DpapiProtector.UnprotectText(null!));
        Assert.Throws<ArgumentNullException>(() => DpapiProtector.ProtectBytes(null!));
        Assert.Throws<ArgumentNullException>(() => DpapiProtector.UnprotectBytes(null!));
    }

    [Fact]
    public void AppStoragePaths_ResolveWithOverride_CreatesSubdirectoriesAndExpectedPaths()
    {
        string tempRoot = CreateTempDir();
        AppStoragePaths paths = AppStoragePaths.Resolve(tempRoot);

        Assert.Equal(Path.GetFullPath(tempRoot), paths.BaseDir);
        Assert.Equal(Path.Combine(paths.BaseDir, "mypartner.db"), paths.DbPath);
        Assert.Equal(Path.Combine(paths.BaseDir, "clipboard_images"), paths.ClipboardImagesDir);
        Assert.Equal(Path.Combine(paths.BaseDir, "WebView2Data"), paths.WebView2DataDir);
        Assert.True(Directory.Exists(paths.BaseDir));
        Assert.True(Directory.Exists(paths.ClipboardImagesDir));
        Assert.True(Directory.Exists(paths.WebView2DataDir));
    }

    [Fact]
    public void AppStoragePaths_ResolveWithoutOverride_FallsBackToLocalAppDataInUnpackagedTests()
    {
        AppStoragePaths paths = AppStoragePaths.Resolve();
        string expectedBase = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MyPartner");

        Assert.Equal(expectedBase, paths.BaseDir);
        Assert.Equal(Path.Combine(expectedBase, "mypartner.db"), paths.DbPath);
        Assert.True(Directory.Exists(paths.ClipboardImagesDir));
        Assert.True(Directory.Exists(paths.WebView2DataDir));
    }

    [Fact]
    public async Task DatabaseInitialize_CreatesAllEightTablesIdempotently()
    {
        AppStoragePaths paths = AppStoragePaths.Resolve(CreateTempDir());
        await using SqliteConnection conn = await MyPartnerDatabase.InitializeAsync(paths.DbPath);
        await using SqliteConnection conn2 = await MyPartnerDatabase.InitializeAsync(paths.DbPath);

        IReadOnlyList<string> tables = await MyPartnerDatabase.ListTableNamesAsync(conn2);
        Assert.Equal(
            new[]
            {
                "ai_messages",
                "ai_provider_secrets",
                "ai_sessions",
                "calendar_events",
                "checklist_items",
                "clipboard_history",
                "file_shelf_items",
                "notebook_sources",
                "notebooks",
                "pomodoro_sessions",
                "scratchpad_notes",
                "settings",
                "timers_alarms"
            },
            tables.OrderBy(t => t, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task DatabaseInitialize_MigratesV1DatabaseToV2WithoutDataLoss()
    {
        AppStoragePaths paths = AppStoragePaths.Resolve(CreateTempDir());
        await using (SqliteConnection legacyConn = new(new SqliteConnectionStringBuilder { DataSource = paths.DbPath, Mode = SqliteOpenMode.ReadWriteCreate }.ToString()))
        {
            await legacyConn.OpenAsync();
            await using SqliteCommand cmd = legacyConn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE settings (key TEXT PRIMARY KEY, value_json TEXT NOT NULL, updated_at TEXT NOT NULL);
                INSERT INTO settings (key, value_json, updated_at) VALUES ('language', '"ja"', '2026-12-01T00:00:00Z');
                PRAGMA user_version = 1;
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        await using SqliteConnection upgraded = await MyPartnerDatabase.InitializeAsync(paths.DbPath);
        await using SqliteCommand verCmd = upgraded.CreateCommand();
        verCmd.CommandText = "PRAGMA user_version;";
        Assert.Equal(3L, Convert.ToInt64(await verCmd.ExecuteScalarAsync()));

        await using SqliteCommand readCmd = upgraded.CreateCommand();
        readCmd.CommandText = "SELECT value_json FROM settings WHERE key = 'language';";
        Assert.Equal("\"ja\"", (await readCmd.ExecuteScalarAsync())?.ToString());

        IReadOnlyList<string> tables = await MyPartnerDatabase.ListTableNamesAsync(upgraded);
        Assert.Contains("ai_sessions", tables);
        Assert.Contains("ai_messages", tables);
        Assert.Contains("ai_provider_secrets", tables);
        Assert.Contains("notebooks", tables);
        Assert.Contains("notebook_sources", tables);
    }

    [Fact]
    public async Task DatabaseInitialize_EnablesWalModeForeignKeysAndSchemaVersion()
    {
        AppStoragePaths paths = AppStoragePaths.Resolve(CreateTempDir());
        await using SqliteConnection conn = await MyPartnerDatabase.InitializeAsync(paths.DbPath);

        await using SqliteCommand walCmd = conn.CreateCommand();
        walCmd.CommandText = "PRAGMA journal_mode;";
        string? journalMode = (await walCmd.ExecuteScalarAsync())?.ToString();
        Assert.Equal("wal", journalMode, ignoreCase: true);

        await using SqliteCommand fkCmd = conn.CreateCommand();
        fkCmd.CommandText = "PRAGMA foreign_keys;";
        long foreignKeys = Convert.ToInt64(await fkCmd.ExecuteScalarAsync());
        Assert.Equal(1L, foreignKeys);

        await using SqliteCommand verCmd = conn.CreateCommand();
        verCmd.CommandText = "PRAGMA user_version;";
        long userVersion = Convert.ToInt64(await verCmd.ExecuteScalarAsync());
        Assert.True(userVersion >= 1L);

        // Verify foreign key constraint is enforced on pomodoro_sessions.task_id -> checklist_items(id)
        await using SqliteCommand invalidFkCmd = conn.CreateCommand();
        invalidFkCmd.CommandText = """
            INSERT INTO pomodoro_sessions (task_id, phase, duration_sec, completed, started_at)
            VALUES (999999, 'focus', 1500, 0, '2026-11-29T00:00:00Z');
            """;
        await Assert.ThrowsAsync<SqliteException>(() => invalidFkCmd.ExecuteNonQueryAsync());
    }
}
