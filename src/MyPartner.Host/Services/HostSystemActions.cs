using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MyPartner.Core.Bridge;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;
using MyPartner.Core.Storage;
using MyPartner.Host.Interop;
using WpfClipboard = System.Windows.Clipboard;

namespace MyPartner.Host.Services;

/// <summary>
/// Implements <see cref="ISystemWindowActions"/> using native WPF/Win32 dialogs,
/// shell browser launching, clipboard writing, and WinRT <see cref="StartupTaskService"/>.
/// </summary>
internal sealed class HostSystemActions : ISystemWindowActions
{
    private readonly Dispatcher _dispatcher;
    private readonly Action<IReadOnlyList<Core.Island.HitRectDip>> _setHitRects;
    private readonly Action _requestFocus;
    private readonly Action _releaseFocus;
    private readonly Func<Task> _openSettingsWindowAsync;
    private readonly Func<string?, string?, string?, Task>? _openAiStudioAsync;
    private readonly Func<Task>? _openLyricsStageAsync;
    private readonly Func<Window?> _getDialogOwner;
    private readonly StartupTaskService? _startupTaskService;
    private readonly Action? _onBeforeClipboardWrite;
    private readonly Action<uint>? _onAfterClipboardWrite;
    private readonly string _localDataDir;

    public HostSystemActions(
        Dispatcher dispatcher,
        Action<IReadOnlyList<Core.Island.HitRectDip>> setHitRects,
        Action requestFocus,
        Action releaseFocus,
        Func<Task> openSettingsWindowAsync,
        Func<Window?> getDialogOwner,
        StartupTaskService? startupTaskService = null,
        Action? onBeforeClipboardWrite = null,
        Action<uint>? onAfterClipboardWrite = null,
        string? localDataDir = null,
        Func<string?, string?, string?, Task>? openAiStudioAsync = null,
        Func<Task>? openLyricsStageAsync = null)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _setHitRects = setHitRects ?? throw new ArgumentNullException(nameof(setHitRects));
        _requestFocus = requestFocus ?? throw new ArgumentNullException(nameof(requestFocus));
        _releaseFocus = releaseFocus ?? throw new ArgumentNullException(nameof(releaseFocus));
        _openSettingsWindowAsync = openSettingsWindowAsync ?? throw new ArgumentNullException(nameof(openSettingsWindowAsync));
        _openAiStudioAsync = openAiStudioAsync;
        _openLyricsStageAsync = openLyricsStageAsync;
        _getDialogOwner = getDialogOwner ?? throw new ArgumentNullException(nameof(getDialogOwner));
        _startupTaskService = startupTaskService;
        _onBeforeClipboardWrite = onBeforeClipboardWrite;
        _onAfterClipboardWrite = onAfterClipboardWrite;
        _localDataDir = string.IsNullOrWhiteSpace(localDataDir)
            ? AppStoragePaths.Resolve().BaseDir
            : Path.GetFullPath(localDataDir);
    }

    public Task SetHitRectsAsync(IReadOnlyList<Core.Island.HitRectDip> rects, CancellationToken cancellationToken = default) =>
        RunOnUiAsync(() => _setHitRects(rects), cancellationToken);

    public Task RequestFocusAsync(CancellationToken cancellationToken = default) =>
        RunOnUiAsync(_requestFocus, cancellationToken);

    public Task ReleaseFocusAsync(CancellationToken cancellationToken = default) =>
        RunOnUiAsync(_releaseFocus, cancellationToken);

    public Task OpenSettingsWindowAsync(CancellationToken cancellationToken = default) =>
        RunOnUiAsync(_openSettingsWindowAsync, cancellationToken);

    public Task OpenAiStudioAsync(
        string? initialView = null,
        string? initialSessionId = null,
        string? initialText = null,
        CancellationToken cancellationToken = default) =>
        _openAiStudioAsync is not null
            ? RunOnUiAsync(() => _openAiStudioAsync(initialView, initialSessionId, initialText), cancellationToken)
            : Task.CompletedTask;

    public Task OpenLyricsStageAsync(CancellationToken cancellationToken = default) =>
        _openLyricsStageAsync is not null
            ? RunOnUiAsync(_openLyricsStageAsync, cancellationToken)
            : Task.CompletedTask;

    public async Task<bool> SetStartupAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        if (_startupTaskService is null)
        {
            return enabled;
        }

        StartupToggleResult result = await _startupTaskService.SetEnabledAsync(enabled, cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            throw new InvalidOperationException(result.Message ?? "Unable to update Windows Startup setting.");
        }

        return result.Enabled;
    }

    public Task OpenExternalLinkAsync(Uri url, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!BridgeSecurityGuard.IsAllowedExternalLink(url.AbsoluteUri))
        {
            throw new ArgumentException("Only http:// and https:// URLs with a valid host are allowed.", nameof(url));
        }

        cancellationToken.ThrowIfCancellationRequested();
        StartShellProcess(
            new ProcessStartInfo(url.AbsoluteUri)
            {
                UseShellExecute = true,
            },
            "Unable to open external link");

        return Task.CompletedTask;
    }

    public Task CopyClipboardItemAsync(
        ClipboardEntry entry,
        byte[]? imageBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return RunOnUiAsync(() =>
        {
            _onBeforeClipboardWrite?.Invoke();
            try
            {
                if (string.Equals(entry.ContentType, "image", StringComparison.OrdinalIgnoreCase) &&
                    imageBytes is { Length: > 0 })
                {
                    using var ms = new MemoryStream(imageBytes, writable: false);
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = ms;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    WpfClipboard.SetImage(bitmap);
                    return;
                }

                if (!string.IsNullOrEmpty(entry.TextContent))
                {
                    WpfClipboard.SetText(entry.TextContent);
                }
            }
            catch (Exception ex) when (ex is COMException or ExternalException or IOException or Win32Exception or InvalidOperationException or NotSupportedException)
            {
                throw new InvalidOperationException($"Unable to write item to the Windows clipboard: {ex.Message}", ex);
            }
            finally
            {
                _onAfterClipboardWrite?.Invoke(Win32Interop.GetClipboardSequenceNumber());
            }
        }, cancellationToken);
    }

    public Task<string?> PickIcsFilePathAsync(CancellationToken cancellationToken = default) =>
        RunOnUiAsync(() =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Import Calendar (.ics)",
                Filter = "iCalendar files (*.ics)|*.ics|All files (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false,
            };

            return ShowFileDialog(dialog) == true ? dialog.FileName : null;
        }, cancellationToken);

    public Task<string?> PickBackupImportPathAsync(CancellationToken cancellationToken = default) =>
        RunOnUiAsync(() =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Import MyPartner JSON Backup",
                Filter = "JSON backup (*.json)|*.json|All files (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false,
            };

            return ShowFileDialog(dialog) == true ? dialog.FileName : null;
        }, cancellationToken);

    public async Task<string?> SaveBackupExportAsync(string jsonContent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(jsonContent);

        string? selectedPath = await RunOnUiAsync(() =>
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export MyPartner JSON Backup",
                Filter = "JSON backup (*.json)|*.json",
                DefaultExt = ".json",
                AddExtension = true,
                FileName = $"mypartner-backup-{DateTime.Now:yyyyMMdd}.json",
            };

            return ShowFileDialog(dialog) == true ? dialog.FileName : null;
        }, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return null;
        }

        PathValidationResult validation = FilePathValidator.ValidateLocalPath(selectedPath);
        if (!validation.IsValid)
        {
            throw new ArgumentException(validation.RejectionReason ?? "Invalid backup export path.", nameof(jsonContent));
        }

        try
        {
            await File.WriteAllTextAsync(validation.CanonicalPath, jsonContent, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Unable to write backup file: {ex.Message}", ex);
        }

        return validation.CanonicalPath;
    }

    public Task<AppLocationResult> OpenAppLocationAsync(string target, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.Equals(target, "data", StringComparison.Ordinal))
        {
            Directory.CreateDirectory(_localDataDir);
            PathValidationResult dataValidation = FilePathValidator.ValidateLocalPath(_localDataDir);
            if (!dataValidation.IsValid || FilePathValidator.ContainsReparsePointInPath(dataValidation.CanonicalPath))
            {
                throw new InvalidOperationException("Local data directory failed safety validation.");
            }

            LaunchExplorerFolder(dataValidation.CanonicalPath);
            return Task.FromResult(new AppLocationResult("data", dataValidation.CanonicalPath, HasUpdater: false));
        }

        if (string.Equals(target, "install", StringComparison.Ordinal))
        {
            (string? repoRoot, _) = ResolveRepoRoot(AppContext.BaseDirectory);
            if (!string.IsNullOrWhiteSpace(repoRoot))
            {
                string updateCmd = Path.Combine(repoRoot, "update.cmd");
                if (File.Exists(updateCmd) &&
                    !updateCmd.Contains('"', StringComparison.Ordinal) &&
                    !FilePathValidator.ContainsReparsePointInPath(updateCmd))
                {
                    StartShellProcess(
                        new ProcessStartInfo("explorer.exe")
                        {
                            Arguments = $"/select,\"{updateCmd}\"",
                            UseShellExecute = false,
                        },
                        "Unable to open MyPartner install folder");
                    return Task.FromResult(new AppLocationResult("install", repoRoot, HasUpdater: true));
                }

                LaunchExplorerFolder(repoRoot);
                return Task.FromResult(new AppLocationResult("install", repoRoot, HasUpdater: false));
            }

            string fallbackDir = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);
            LaunchExplorerFolder(fallbackDir);
            return Task.FromResult(new AppLocationResult("install", fallbackDir, HasUpdater: false));
        }

        throw new ArgumentException("Unsupported location target.", nameof(target));
    }

    public Task<AppUpdateLaunchResult> RunUpdateAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        (string? repoRoot, string? customInstallDir) = ResolveRepoRoot(AppContext.BaseDirectory);
        string fallbackFolder = repoRoot ?? Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);

        if (string.IsNullOrWhiteSpace(repoRoot) ||
            !Directory.Exists(Path.Combine(repoRoot, ".git")))
        {
            LaunchExplorerFolder(fallbackFolder);
            return Task.FromResult(new AppUpdateLaunchResult(Started: false, Reason: "no_git_repo", RepoPath: fallbackFolder));
        }

        string updatePs1 = Path.Combine(repoRoot, "packaging", "Update-MyPartner.ps1");
        PathValidationResult scriptValidation = FilePathValidator.ValidateLocalPath(updatePs1);
        if (!scriptValidation.IsValid ||
            !File.Exists(scriptValidation.CanonicalPath) ||
            FilePathValidator.ContainsReparsePointInPath(scriptValidation.CanonicalPath))
        {
            LaunchExplorerFolder(repoRoot);
            return Task.FromResult(new AppUpdateLaunchResult(Started: false, Reason: "updater_missing", RepoPath: repoRoot));
        }

        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = true,
            WorkingDirectory = repoRoot,
        };
        psi.ArgumentList.Add("-NoExit");
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-File");
        psi.ArgumentList.Add(scriptValidation.CanonicalPath);
        psi.ArgumentList.Add("-NoPause");

        if (!string.IsNullOrWhiteSpace(customInstallDir) && !customInstallDir.Contains('"', StringComparison.Ordinal))
        {
            PathValidationResult installValidation = FilePathValidator.ValidateLocalPath(customInstallDir);
            if (installValidation.IsValid && !FilePathValidator.ContainsReparsePointInPath(installValidation.CanonicalPath))
            {
                string defaultBinOut = Path.GetFullPath(Path.Combine(repoRoot, "src", "MyPartner.Host", "bin", "Release", "net9.0-windows10.0.19041.0"))
                    .TrimEnd(Path.DirectorySeparatorChar);
                string normalizedInstall = installValidation.CanonicalPath.TrimEnd(Path.DirectorySeparatorChar);
                if (!string.Equals(normalizedInstall, defaultBinOut, StringComparison.OrdinalIgnoreCase))
                {
                    psi.ArgumentList.Add("-InstallDir");
                    psi.ArgumentList.Add(normalizedInstall);
                }
            }
        }

        StartShellProcess(psi, "Unable to launch MyPartner updater");
        return Task.FromResult(new AppUpdateLaunchResult(Started: true, Reason: "started", RepoPath: repoRoot));
    }

    public Task<QuickSystemActionResult> ExecuteQuickSystemActionAsync(string action, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        switch (action)
        {
            case "lockPc":
            {
                bool ok = Win32Interop.LockWorkStation();
                return Task.FromResult(new QuickSystemActionResult(ok, action, ok ? "PC locked." : "Failed to lock workstation."));
            }
            case "sleepPc":
            {
                bool ok = Win32Interop.SetSuspendState(hibernate: false, forceCritical: false, disableWakeEvent: false);
                return Task.FromResult(new QuickSystemActionResult(ok, action, ok ? "Entering sleep mode." : "Failed to enter sleep mode."));
            }
            case "toggleDarkMode":
            {
                bool darkEnabled = ToggleWindowsDarkMode();
                return Task.FromResult(new QuickSystemActionResult(
                    true,
                    action,
                    darkEnabled ? "Windows Dark Mode enabled." : "Windows Light Mode enabled.",
                    darkEnabled));
            }
            case "openSoundSettings":
            {
                StartShellProcess(
                    new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true },
                    "Unable to open Windows Sound Settings");
                return Task.FromResult(new QuickSystemActionResult(true, action, "Opened Windows Sound Settings."));
            }
            default:
                throw new ArgumentException($"Unsupported quick system action '{action}'.", nameof(action));
        }
    }

    private static bool ToggleWindowsDarkMode()
    {
        const string personalizeSubKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        using Microsoft.Win32.RegistryKey key =
            Microsoft.Win32.Registry.CurrentUser.CreateSubKey(personalizeSubKey, writable: true)
            ?? throw new InvalidOperationException("Cannot access Windows Personalize registry key.");

        object? rawAppsLight = key.GetValue("AppsUseLightTheme");
        bool currentlyLight = rawAppsLight switch
        {
            int i => i != 0,
            long l => l != 0,
            _ => true,
        };

        int nextLightVal = currentlyLight ? 0 : 1;
        key.SetValue("AppsUseLightTheme", nextLightVal, Microsoft.Win32.RegistryValueKind.DWord);
        key.SetValue("SystemUsesLightTheme", nextLightVal, Microsoft.Win32.RegistryValueKind.DWord);

        _ = Win32Interop.SendMessageTimeoutW(
            Win32Interop.HWND_BROADCAST,
            Win32Interop.WM_SETTINGCHANGE,
            0,
            "ImmersiveColorSet",
            Win32Interop.SMTO_ABORTIFHUNG,
            250,
            out _);

        return nextLightVal == 0;
    }

    internal static (string? RepoRoot, string? CustomInstallDir) ResolveRepoRoot(string baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory))
        {
            return (null, null);
        }

        string fullBase = Path.GetFullPath(baseDirectory).TrimEnd(Path.DirectorySeparatorChar);

        // 1. Check install-info.json first so custom InstallDir captures original repoRoot & installDir accurately.
        string? recordedRepoRoot = null;
        string? recordedInstallDir = null;
        string installInfoPath = Path.Combine(fullBase, "install-info.json");
        if (File.Exists(installInfoPath) && !FilePathValidator.ContainsReparsePointInPath(installInfoPath))
        {
            try
            {
                var info = new FileInfo(installInfoPath);
                if (info.Length <= 16_384)
                {
                    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(installInfoPath, Encoding.UTF8));
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        if (doc.RootElement.TryGetProperty("repoRoot", out JsonElement repoProp) &&
                            repoProp.ValueKind == JsonValueKind.String)
                        {
                            recordedRepoRoot = repoProp.GetString();
                        }

                        if (doc.RootElement.TryGetProperty("installDir", out JsonElement dirProp) &&
                            dirProp.ValueKind == JsonValueKind.String)
                        {
                            recordedInstallDir = dirProp.GetString();
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Ignore malformed or unreadable install-info.json and fall back to ancestor probe.
            }
        }

        if (IsValidRepoRoot(recordedRepoRoot, out string canonicalRecordedRepo))
        {
            return (canonicalRecordedRepo, recordedInstallDir);
        }

        // 2. Walk up to 6 parent directories from baseDirectory looking for MyPartner.sln + packaging\Update-MyPartner.ps1.
        DirectoryInfo? cursor = new(fullBase);
        for (int depth = 0; depth <= 6 && cursor is not null; depth++, cursor = cursor.Parent)
        {
            if (IsValidRepoRoot(cursor.FullName, out string canonicalAncestor))
            {
                return (canonicalAncestor, recordedInstallDir);
            }
        }

        return (null, null);
    }

    private static bool IsValidRepoRoot(string? candidate, out string canonicalPath)
    {
        canonicalPath = string.Empty;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        PathValidationResult validation = FilePathValidator.ValidateLocalPath(candidate);
        if (!validation.IsValid || !Directory.Exists(validation.CanonicalPath))
        {
            return false;
        }

        if (FilePathValidator.ContainsReparsePointInPath(validation.CanonicalPath))
        {
            return false;
        }

        string sln = Path.Combine(validation.CanonicalPath, "MyPartner.sln");
        string updatePs1 = Path.Combine(validation.CanonicalPath, "packaging", "Update-MyPartner.ps1");
        if (!File.Exists(sln) || !File.Exists(updatePs1))
        {
            return false;
        }

        canonicalPath = validation.CanonicalPath;
        return true;
    }

    private static void LaunchExplorerFolder(string folderPath)
    {
        var psi = new ProcessStartInfo("explorer.exe")
        {
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(folderPath);
        StartShellProcess(psi, "Unable to open folder in Windows Explorer");
    }

    private static void StartShellProcess(ProcessStartInfo startInfo, string failureContext)
    {
        try
        {
            _ = Process.Start(startInfo);
        }
        catch (Exception ex) when (ex is Win32Exception or COMException or IOException or InvalidOperationException)
        {
            throw new InvalidOperationException($"{failureContext}: {ex.Message}", ex);
        }
    }

    private bool? ShowFileDialog(Microsoft.Win32.FileDialog dialog)
    {
        try
        {
            Window? owner = _getDialogOwner();
            return owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        }
        catch (Exception ex) when (ex is COMException or ExternalException or Win32Exception or InvalidOperationException)
        {
            throw new InvalidOperationException($"Unable to display Windows file dialog: {ex.Message}", ex);
        }
    }

    private Task RunOnUiAsync(Action action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_dispatcher.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }

        return _dispatcher.InvokeAsync(action, DispatcherPriority.Normal, cancellationToken).Task;
    }

    private Task RunOnUiAsync(Func<Task> action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_dispatcher.CheckAccess())
        {
            return action();
        }

        return _dispatcher.InvokeAsync(action, DispatcherPriority.Normal, cancellationToken).Task.Unwrap();
    }

    private Task<T> RunOnUiAsync<T>(Func<T> func, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_dispatcher.CheckAccess())
        {
            return Task.FromResult(func());
        }

        return _dispatcher.InvokeAsync(func, DispatcherPriority.Normal, cancellationToken).Task;
    }
}
