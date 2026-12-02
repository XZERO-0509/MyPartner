using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using MyPartner.Core.Bridge;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;
using WpfClipboard = System.Windows.Clipboard;
using WpfDataFormats = System.Windows.DataFormats;
using WpfDataObject = System.Windows.DataObject;
using WpfDragDrop = System.Windows.DragDrop;
using WpfDragDropEffects = System.Windows.DragDropEffects;

namespace MyPartner.Host.Services;

/// <summary>
/// Implements <see cref="ISystemWindowActions"/> and <see cref="IFileShelfActions"/>
/// using native WPF/Win32 dialogs, shell launching, and clipboard APIs.
/// </summary>
internal sealed class HostSystemActions : ISystemWindowActions, IFileShelfActions
{
    private readonly Dispatcher _dispatcher;
    private readonly Action<IReadOnlyList<Core.Island.HitRectDip>> _setHitRects;
    private readonly Action _requestFocus;
    private readonly Action _releaseFocus;
    private readonly Func<Task> _openSettingsWindowAsync;
    private readonly Func<Window?> _getDialogOwner;
    private readonly Func<DependencyObject?> _getDragSource;

    public HostSystemActions(
        Dispatcher dispatcher,
        Action<IReadOnlyList<Core.Island.HitRectDip>> setHitRects,
        Action requestFocus,
        Action releaseFocus,
        Func<Task> openSettingsWindowAsync,
        Func<Window?> getDialogOwner,
        Func<DependencyObject?> getDragSource)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _setHitRects = setHitRects ?? throw new ArgumentNullException(nameof(setHitRects));
        _requestFocus = requestFocus ?? throw new ArgumentNullException(nameof(requestFocus));
        _releaseFocus = releaseFocus ?? throw new ArgumentNullException(nameof(releaseFocus));
        _openSettingsWindowAsync = openSettingsWindowAsync ?? throw new ArgumentNullException(nameof(openSettingsWindowAsync));
        _getDialogOwner = getDialogOwner ?? throw new ArgumentNullException(nameof(getDialogOwner));
        _getDragSource = getDragSource ?? throw new ArgumentNullException(nameof(getDragSource));
    }

    public Task SetHitRectsAsync(IReadOnlyList<Core.Island.HitRectDip> rects, CancellationToken cancellationToken = default) =>
        RunOnUiAsync(() => _setHitRects(rects), cancellationToken);

    public Task RequestFocusAsync(CancellationToken cancellationToken = default) =>
        RunOnUiAsync(_requestFocus, cancellationToken);

    public Task ReleaseFocusAsync(CancellationToken cancellationToken = default) =>
        RunOnUiAsync(_releaseFocus, cancellationToken);

    public Task OpenSettingsWindowAsync(CancellationToken cancellationToken = default) =>
        RunOnUiAsync(_openSettingsWindowAsync, cancellationToken);

    /// <summary>
    /// Safe Task 9 fallback until Task 11 adds WinRT <c>StartupTaskService</c> with Sparse Package identity.
    /// </summary>
    public Task<bool> SetStartupAsync(bool enabled, CancellationToken cancellationToken = default) =>
        Task.FromResult(enabled);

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

    public Task<IReadOnlyList<string>> PickFilesAsync(CancellationToken cancellationToken = default) =>
        RunOnUiAsync<IReadOnlyList<string>>(() =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Pin Files to MyPartner Shelf",
                Filter = "All files (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = true,
            };

            return ShowFileDialog(dialog) == true ? dialog.FileNames : [];
        }, cancellationToken);

    public Task StartDragOutAsync(FileShelfItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        return RunOnUiAsync(() =>
        {
            PathValidationResult validation = FilePathValidator.ValidateLocalPath(item.FilePath);
            if (!validation.IsValid || !File.Exists(validation.CanonicalPath))
            {
                return;
            }

            DependencyObject? dragSource = _getDragSource();
            if (dragSource is null)
            {
                return;
            }

            var dataObject = new WpfDataObject(WpfDataFormats.FileDrop, new[] { validation.CanonicalPath });
            try
            {
                _ = WpfDragDrop.DoDragDrop(dragSource, dataObject, WpfDragDropEffects.Copy);
            }
            catch (Exception ex) when (ex is COMException or ExternalException or Win32Exception or IOException or InvalidOperationException)
            {
                throw new InvalidOperationException($"File drag-out failed: {ex.Message}", ex);
            }
        }, cancellationToken);
    }

    public Task<FileOpenAction> OpenFileAsync(
        FileShelfItem item,
        FileOpenAction action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        cancellationToken.ThrowIfCancellationRequested();

        PathValidationResult validation = FilePathValidator.ValidateLocalPath(item.FilePath);
        if (!validation.IsValid)
        {
            throw new ArgumentException(validation.RejectionReason ?? "Invalid file path.", nameof(item));
        }

        FileOpenAction effectiveAction = FilePathValidator.DetermineOpenAction(validation.CanonicalPath);
        switch (effectiveAction)
        {
            case FileOpenAction.Missing:
                return Task.FromResult(FileOpenAction.Missing);

            case FileOpenAction.RevealInExplorer:
                RevealCanonicalPathInExplorer(validation.CanonicalPath);
                return Task.FromResult(FileOpenAction.RevealInExplorer);

            case FileOpenAction.OpenDirect:
                StartShellProcess(
                    new ProcessStartInfo(validation.CanonicalPath)
                    {
                        UseShellExecute = true,
                    },
                    "Unable to open file in Windows Shell");

                return Task.FromResult(FileOpenAction.OpenDirect);

            default:
                return Task.FromResult(FileOpenAction.Missing);
        }
    }

    public Task RevealFileAsync(FileShelfItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        cancellationToken.ThrowIfCancellationRequested();

        PathValidationResult validation = FilePathValidator.ValidateLocalPath(item.FilePath);
        if (!validation.IsValid)
        {
            throw new ArgumentException(validation.RejectionReason ?? "Invalid file path.", nameof(item));
        }

        if (File.Exists(validation.CanonicalPath))
        {
            RevealCanonicalPathInExplorer(validation.CanonicalPath);
        }

        return Task.CompletedTask;
    }

    private static void RevealCanonicalPathInExplorer(string canonicalPath) =>
        StartShellProcess(
            new ProcessStartInfo("explorer.exe")
            {
                Arguments = $"/select,\"{canonicalPath}\"",
                UseShellExecute = false,
            },
            "Unable to reveal file in Explorer");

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
