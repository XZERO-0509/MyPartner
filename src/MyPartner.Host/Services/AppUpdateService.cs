using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using MyPartner.Core.Bridge;
using MyPartner.Core.Repositories;
using MyPartner.Core.Updates;

namespace MyPartner.Host.Services;

/// <summary>
/// Checks GitHub Releases for newer MyPartner builds, verifies SHA-256 checksums,
/// supports user deferral ("Ask Me Later"), and executes silent self-updating Inno Setup installs.
/// </summary>
internal sealed class AppUpdateService : IAppUpdateService, IDisposable
{
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/XZERO-0509/MyPartner/releases/latest";
    private const string DeferralSettingKey = "appUpdateDeferral";
    private static readonly TimeSpan InitialCheckDelay = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan PeriodicCheckInterval = TimeSpan.FromHours(6);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private sealed record DeferralRecord(string? Version, long? UntilUtcMs);

    private readonly SettingsRepository _settingsRepository;
    private readonly SemaphoreSlim _dbGate;
    private readonly Action _requestAppShutdown;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly string _currentVersion;
    private readonly SemaphoreSlim _opGate = new(1, 1);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly object _stateLock = new();

    private AppUpdateStateSnapshot _state;
    private GitHubReleaseInfo? _latestRelease;
    private bool _deferralLoaded;
    private bool _started;
    private Task? _backgroundLoopTask;
    private volatile bool _disposed;

    public AppUpdateService(
        SettingsRepository settingsRepository,
        SemaphoreSlim dbGate,
        Action requestAppShutdown,
        HttpClient? httpClient = null,
        string? currentVersionOverride = null)
    {
        _settingsRepository = settingsRepository ?? throw new ArgumentNullException(nameof(settingsRepository));
        _dbGate = dbGate ?? throw new ArgumentNullException(nameof(dbGate));
        _requestAppShutdown = requestAppShutdown ?? throw new ArgumentNullException(nameof(requestAppShutdown));

        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            _httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromMinutes(10),
            };
            _httpClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MyPartner", "2.6.0"));
            _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            _ownsHttpClient = true;
        }

        _currentVersion = string.IsNullOrWhiteSpace(currentVersionOverride)
            ? ResolveCurrentVersion()
            : AppUpdateHelper.NormalizeVersionLabel(currentVersionOverride);

        _state = new AppUpdateStateSnapshot(
            CurrentVersion: _currentVersion,
            Status: "idle",
            UpdateMode: "ask");
    }

    public event Action<AppUpdateStateSnapshot>? StateChanged;

    public void Start()
    {
        lock (_stateLock)
        {
            if (_disposed || _started)
            {
                return;
            }

            _started = true;
            _backgroundLoopTask = RunBackgroundLoopAsync(_disposeCts.Token);
        }
    }

    public void UpdateSettings(HostSettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string nextMode = string.Equals(settings.UpdateMode, "auto", StringComparison.OrdinalIgnoreCase)
            ? "auto"
            : "ask";

        bool triggerAutoInstall = false;
        AppUpdateStateSnapshot snapshot;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            if (string.Equals(_state.UpdateMode, nextMode, StringComparison.Ordinal))
            {
                return;
            }

            _state = _state with { UpdateMode = nextMode };
            snapshot = _state;
            triggerAutoInstall = nextMode == "auto" &&
                                 string.Equals(_state.Status, "available", StringComparison.Ordinal) &&
                                 !string.IsNullOrWhiteSpace(_latestRelease?.InstallerDownloadUrl);
        }

        EmitState(snapshot);

        if (triggerAutoInstall)
        {
            _ = Task.Run(() => DownloadAndInstallAsync(_disposeCts.Token));
        }
    }

    public async Task<AppUpdateStateSnapshot> GetStateAsync(CancellationToken cancellationToken = default)
    {
        await EnsureDeferralLoadedAsync(cancellationToken).ConfigureAwait(false);
        lock (_stateLock)
        {
            return _state;
        }
    }

    public async Task<AppUpdateStateSnapshot> CheckForUpdatesAsync(bool manual = false, CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return _state;
        }

        await EnsureDeferralLoadedAsync(cancellationToken).ConfigureAwait(false);
        await _opGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return _state;
            }

            UpdateState(s => s with
            {
                Status = "checking",
                ErrorMessage = null,
            });

            using var req = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
            using HttpResponseMessage resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);

            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                _latestRelease = null;
                return UpdateState(s => s with
                {
                    Status = "upToDate",
                    LatestVersion = _currentVersion,
                    ReleaseName = null,
                    ReleaseNotes = null,
                    DownloadUrl = null,
                    AssetSizeBytes = null,
                    DownloadProgress = null,
                    ErrorMessage = null,
                    LastCheckedUtcMs = nowMs,
                });
            }

            if (!resp.IsSuccessStatusCode)
            {
                string errMsg = manual
                    ? $"Unable to reach update server (HTTP {(int)resp.StatusCode})."
                    : string.Empty;
                return UpdateState(s => s with
                {
                    Status = manual ? "error" : "idle",
                    ErrorMessage = string.IsNullOrEmpty(errMsg) ? null : errMsg,
                    LastCheckedUtcMs = nowMs,
                });
            }

            string json = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!AppUpdateHelper.ParseGitHubReleaseJson(json, out GitHubReleaseInfo? release) || release is null)
            {
                _latestRelease = null;
                return UpdateState(s => s with
                {
                    Status = "upToDate",
                    LatestVersion = _currentVersion,
                    ErrorMessage = null,
                    LastCheckedUtcMs = nowMs,
                });
            }

            _latestRelease = release;
            bool isNewer = AppUpdateHelper.IsNewerVersion(_currentVersion, release.Version);
            if (!isNewer || string.IsNullOrWhiteSpace(release.InstallerDownloadUrl))
            {
                return UpdateState(s => s with
                {
                    Status = "upToDate",
                    LatestVersion = release.Version,
                    ReleaseName = release.ReleaseName,
                    ReleaseNotes = release.ReleaseNotes,
                    DownloadUrl = null,
                    ReleasePageUrl = release.ReleasePageUrl,
                    AssetSizeBytes = null,
                    DownloadProgress = null,
                    ErrorMessage = null,
                    LastCheckedUtcMs = nowMs,
                });
            }

            bool isDeferred;
            bool isAutoMode;
            lock (_stateLock)
            {
                isDeferred = !manual &&
                             string.Equals(_state.DeferredVersion, release.Version, StringComparison.OrdinalIgnoreCase) &&
                             _state.DeferredUntilUtcMs.HasValue &&
                             nowMs < _state.DeferredUntilUtcMs.Value;
                isAutoMode = string.Equals(_state.UpdateMode, "auto", StringComparison.Ordinal);
            }

            if (isDeferred)
            {
                return UpdateState(s => s with
                {
                    Status = "idle",
                    LatestVersion = release.Version,
                    ReleaseName = release.ReleaseName,
                    ReleaseNotes = release.ReleaseNotes,
                    DownloadUrl = release.InstallerDownloadUrl,
                    ReleasePageUrl = release.ReleasePageUrl,
                    AssetSizeBytes = release.InstallerSizeBytes,
                    DownloadProgress = null,
                    ErrorMessage = null,
                    LastCheckedUtcMs = nowMs,
                });
            }

            AppUpdateStateSnapshot available = UpdateState(s => s with
            {
                Status = "available",
                LatestVersion = release.Version,
                ReleaseName = release.ReleaseName,
                ReleaseNotes = release.ReleaseNotes,
                DownloadUrl = release.InstallerDownloadUrl,
                ReleasePageUrl = release.ReleasePageUrl,
                AssetSizeBytes = release.InstallerSizeBytes,
                DownloadProgress = null,
                ErrorMessage = null,
                LastCheckedUtcMs = nowMs,
            });

            if (isAutoMode && !manual)
            {
                return await DownloadAndInstallLockedAsync(release, cancellationToken).ConfigureAwait(false);
            }

            return available;
        }
        catch (OperationCanceledException)
        {
            return _state;
        }
        catch (Exception ex)
        {
            return UpdateState(s => s with
            {
                Status = manual ? "error" : "idle",
                ErrorMessage = manual ? $"Update check failed: {ex.Message}" : null,
                LastCheckedUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            });
        }
        finally
        {
            _opGate.Release();
        }
    }

    public async Task<AppUpdateStateSnapshot> DownloadAndInstallAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return _state;
        }

        await _opGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            GitHubReleaseInfo? release = _latestRelease;
            if (release is null || string.IsNullOrWhiteSpace(release.InstallerDownloadUrl))
            {
                return UpdateState(s => s with
                {
                    Status = "error",
                    ErrorMessage = "No downloadable installer is available for this release.",
                });
            }

            return await DownloadAndInstallLockedAsync(release, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _opGate.Release();
        }
    }

    public async Task<AppUpdateStateSnapshot> DeferUpdateAsync(
        string? version,
        int deferHours = 24,
        CancellationToken cancellationToken = default)
    {
        await EnsureDeferralLoadedAsync(cancellationToken).ConfigureAwait(false);
        string? targetVersion = string.IsNullOrWhiteSpace(version)
            ? (_latestRelease?.Version ?? _state.LatestVersion)
            : AppUpdateHelper.NormalizeVersionLabel(version);
        int boundedHours = Math.Clamp(deferHours, 1, 168);
        long untilMs = DateTimeOffset.UtcNow.AddHours(boundedHours).ToUnixTimeMilliseconds();

        var record = new DeferralRecord(targetVersion, untilMs);
        await SaveDeferralAsync(record, cancellationToken).ConfigureAwait(false);

        return UpdateState(s => s with
        {
            Status = "idle",
            DeferredVersion = targetVersion,
            DeferredUntilUtcMs = untilMs,
            DownloadProgress = null,
            ErrorMessage = null,
        });
    }

    private async Task<AppUpdateStateSnapshot> DownloadAndInstallLockedAsync(
        GitHubReleaseInfo release,
        CancellationToken cancellationToken)
    {
        if (!AppUpdateHelper.IsTrustedDownloadUrl(release.InstallerDownloadUrl))
        {
            return UpdateState(s => s with
            {
                Status = "error",
                ErrorMessage = "Installer URL failed security validation.",
            });
        }

        if (string.IsNullOrWhiteSpace(release.ChecksumsUrl) ||
            !AppUpdateHelper.IsTrustedDownloadUrl(release.ChecksumsUrl))
        {
            return UpdateState(s => s with
            {
                Status = "error",
                ErrorMessage = "Release checksums file (SHA256SUMS.txt) is missing or untrusted.",
            });
        }

        string safeFileName = string.IsNullOrWhiteSpace(release.InstallerFileName)
            ? $"MyPartner-Setup-{release.Version}.exe"
            : Path.GetFileName(release.InstallerFileName);
        if (!safeFileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            safeFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return UpdateState(s => s with
            {
                Status = "error",
                ErrorMessage = "Installer filename failed security validation.",
            });
        }

        string updatesDir = Path.Combine(Path.GetTempPath(), "MyPartner-Updates");
        Directory.CreateDirectory(updatesDir);
        string tempInstallerPath = Path.Combine(updatesDir, $"{Guid.NewGuid():N}-{safeFileName}");

        try
        {
            UpdateState(s => s with
            {
                Status = "downloading",
                DownloadProgress = 0.0,
                ErrorMessage = null,
            });

            using HttpResponseMessage resp = await _httpClient
                .GetAsync(release.InstallerDownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            string? finalInstallerUrl = resp.RequestMessage?.RequestUri?.AbsoluteUri;
            if (!AppUpdateHelper.IsTrustedDownloadUrl(finalInstallerUrl))
            {
                return UpdateState(s => s with
                {
                    Status = "error",
                    DownloadProgress = null,
                    ErrorMessage = "Installer redirect URL failed security validation.",
                });
            }

            long? totalBytes = resp.Content.Headers.ContentLength ?? release.InstallerSizeBytes;
            long receivedBytes = 0;
            long lastNotifyTick = Environment.TickCount64;

            await using (Stream src = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var dst = new FileStream(tempInstallerPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await src.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    receivedBytes += read;
                    long nowTick = Environment.TickCount64;
                    if (totalBytes is > 0 && nowTick - lastNotifyTick >= 150)
                    {
                        lastNotifyTick = nowTick;
                        double progress = Math.Clamp((double)receivedBytes / totalBytes.Value, 0.0, 0.99);
                        UpdateState(s => s with { DownloadProgress = Math.Round(progress, 3) });
                    }
                }
            }

            using HttpResponseMessage sumResp = await _httpClient
                .GetAsync(release.ChecksumsUrl, cancellationToken)
                .ConfigureAwait(false);
            sumResp.EnsureSuccessStatusCode();

            string? finalChecksumsUrl = sumResp.RequestMessage?.RequestUri?.AbsoluteUri;
            if (!AppUpdateHelper.IsTrustedDownloadUrl(finalChecksumsUrl))
            {
                TryDeleteFile(tempInstallerPath);
                return UpdateState(s => s with
                {
                    Status = "error",
                    DownloadProgress = null,
                    ErrorMessage = "Checksums redirect URL failed security validation.",
                });
            }

            string checksumsText = await sumResp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!AppUpdateHelper.TryExtractSha256ForFile(checksumsText, safeFileName, out string expectedHex))
            {
                TryDeleteFile(tempInstallerPath);
                return UpdateState(s => s with
                {
                    Status = "error",
                    DownloadProgress = null,
                    ErrorMessage = "Release checksum entry is missing for this installer.",
                });
            }

            await using (var verifyStream = File.OpenRead(tempInstallerPath))
            {
                byte[] hashBytes = await SHA256.HashDataAsync(verifyStream, cancellationToken).ConfigureAwait(false);
                string actualHex = Convert.ToHexStringLower(hashBytes);
                if (!string.Equals(expectedHex, actualHex, StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(tempInstallerPath);
                    return UpdateState(s => s with
                    {
                        Status = "error",
                        DownloadProgress = null,
                        ErrorMessage = "Installer checksum verification failed.",
                    });
                }
            }

            AppUpdateStateSnapshot installing = UpdateState(s => s with
            {
                Status = "installing",
                DownloadProgress = 1.0,
                ErrorMessage = null,
            });

            var psi = new ProcessStartInfo(tempInstallerPath)
            {
                Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS",
                UseShellExecute = true,
            };
            _ = Process.Start(psi);

            _ = Task.Run(async () =>
            {
                await Task.Delay(350, CancellationToken.None).ConfigureAwait(false);
                _requestAppShutdown();
            });

            return installing;
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(tempInstallerPath);
            return UpdateState(s => s with { Status = "available", DownloadProgress = null });
        }
        catch (Exception ex)
        {
            TryDeleteFile(tempInstallerPath);
            return UpdateState(s => s with
            {
                Status = "error",
                DownloadProgress = null,
                ErrorMessage = $"Update download failed: {ex.Message}",
            });
        }
    }

    private async Task RunBackgroundLoopAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(InitialCheckDelay, ct).ConfigureAwait(false);
            _ = await CheckForUpdatesAsync(manual: false, ct).ConfigureAwait(false);

            using var timer = new PeriodicTimer(PeriodicCheckInterval);
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                _ = await CheckForUpdatesAsync(manual: false, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    private async Task EnsureDeferralLoadedAsync(CancellationToken ct)
    {
        if (_deferralLoaded)
        {
            return;
        }

        try
        {
            JsonElement? raw;
            await _dbGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                raw = await _settingsRepository.GetAsync(DeferralSettingKey, ct).ConfigureAwait(false);
            }
            finally
            {
                _dbGate.Release();
            }

            if (raw.HasValue && raw.Value.ValueKind == JsonValueKind.Object)
            {
                DeferralRecord? record = raw.Value.Deserialize<DeferralRecord>(JsonOptions);
                if (record is not null)
                {
                    lock (_stateLock)
                    {
                        _state = _state with
                        {
                            DeferredVersion = record.Version,
                            DeferredUntilUtcMs = record.UntilUtcMs,
                        };
                    }
                }
            }
        }
        catch
        {
            // Non-fatal deferral read fallback.
        }
        finally
        {
            _deferralLoaded = true;
        }
    }

    private async Task SaveDeferralAsync(DeferralRecord record, CancellationToken ct)
    {
        JsonElement element = JsonSerializer.SerializeToElement(record, JsonOptions);
        await _dbGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _settingsRepository.SetAsync(DeferralSettingKey, element, ct).ConfigureAwait(false);
        }
        finally
        {
            _dbGate.Release();
        }
    }

    private AppUpdateStateSnapshot UpdateState(Func<AppUpdateStateSnapshot, AppUpdateStateSnapshot> mutator)
    {
        AppUpdateStateSnapshot next;
        lock (_stateLock)
        {
            next = mutator(_state);
            _state = next;
        }

        EmitState(next);
        return next;
    }

    private void EmitState(AppUpdateStateSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            StateChanged?.Invoke(snapshot);
        }
        catch
        {
            // Ignore subscriber exceptions.
        }
    }

    private static string ResolveCurrentVersion()
    {
        Version? asmVer = Assembly.GetEntryAssembly()?.GetName().Version;
        if (asmVer is null || asmVer.Major <= 0 && asmVer.Minor <= 0 && asmVer.Build <= 0)
        {
            return "2.6.0";
        }

        return $"{asmVer.Major}.{asmVer.Minor}.{Math.Max(0, asmVer.Build)}";
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _disposeCts.Cancel();
        try
        {
            _ = _backgroundLoopTask?.Wait(TimeSpan.FromMilliseconds(300));
        }
        catch
        {
            // Ignore cancellation on exit.
        }

        _disposeCts.Dispose();
        _opGate.Dispose();
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
