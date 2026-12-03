using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using MyPartner.Core.Bridge;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;
using WpfDataFormats = System.Windows.DataFormats;
using WpfDataObject = System.Windows.DataObject;
using WpfDragDrop = System.Windows.DragDrop;
using WpfDragDropEffects = System.Windows.DragDropEffects;

namespace MyPartner.Host.Services;

/// <summary>
/// Manages File Shelf execution using ID-only SQLite lookups, strict local path validation,
/// executable blocklist routing to Explorer, and native WPF/Win32 <c>CF_HDROP</c> drag-out.
/// </summary>
internal sealed class FileShelfService : IFileShelfActions
{
    private static readonly string ExplorerExePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        "explorer.exe");

    private readonly ShelfClipboardRepository _repository;
    private readonly Dispatcher _dispatcher;
    private readonly Func<Window?> _getDialogOwner;
    private readonly Func<DependencyObject?> _getDragSource;
    private readonly SemaphoreSlim? _dbGate;
    private readonly Action<ProcessStartInfo> _startProcess;

    public FileShelfService(
        ShelfClipboardRepository repository,
        Dispatcher dispatcher,
        Func<Window?> getDialogOwner,
        Func<DependencyObject?> getDragSource,
        SemaphoreSlim? dbGate = null,
        Action<ProcessStartInfo>? startProcess = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _getDialogOwner = getDialogOwner ?? throw new ArgumentNullException(nameof(getDialogOwner));
        _getDragSource = getDragSource ?? throw new ArgumentNullException(nameof(getDragSource));
        _dbGate = dbGate;
        _startProcess = startProcess ?? DefaultStartShellProcess;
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
                StartProcessGuarded(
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

    public async Task StartDragOutByIdAsync(long itemId, CancellationToken cancellationToken = default)
    {
        FileShelfItem item = await RequireValidatedItemByIdAsync(itemId, cancellationToken).ConfigureAwait(false);
        await StartDragOutAsync(item, cancellationToken).ConfigureAwait(false);
    }

    public async Task<FileOpenAction> OpenFileByIdAsync(long itemId, CancellationToken cancellationToken = default)
    {
        FileShelfItem item = await RequireValidatedItemByIdAsync(itemId, cancellationToken).ConfigureAwait(false);
        FileOpenAction action = FilePathValidator.DetermineOpenAction(item.FilePath);
        return await OpenFileAsync(item, action, cancellationToken).ConfigureAwait(false);
    }

    public async Task RevealFileByIdAsync(long itemId, CancellationToken cancellationToken = default)
    {
        FileShelfItem item = await RequireValidatedItemByIdAsync(itemId, cancellationToken).ConfigureAwait(false);
        await RevealFileAsync(item, cancellationToken).ConfigureAwait(false);
    }

    public Task<bool> RemoveItemAsync(long itemId, CancellationToken cancellationToken = default) =>
        RunWithDbGateAsync(() => _repository.RemoveShelfItemAsync(itemId, cancellationToken), cancellationToken);

    private async Task<FileShelfItem> RequireValidatedItemByIdAsync(long itemId, CancellationToken cancellationToken)
    {
        FileShelfItem? item = await RunWithDbGateAsync(
            () => _repository.GetShelfItemByIdAsync(itemId, cancellationToken),
            cancellationToken).ConfigureAwait(false);

        if (item is null)
        {
            throw new KeyNotFoundException($"File Shelf item {itemId} was not found.");
        }

        PathValidationResult validation = FilePathValidator.ValidateLocalPath(item.FilePath);
        if (!validation.IsValid)
        {
            throw new ArgumentException(validation.RejectionReason ?? "Invalid stored file path.", nameof(itemId));
        }

        return item with { FilePath = validation.CanonicalPath };
    }

    private async Task<T> RunWithDbGateAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        if (_dbGate is null)
        {
            return await operation().ConfigureAwait(false);
        }

        bool acquired = false;
        try
        {
            await _dbGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            return await operation().ConfigureAwait(false);
        }
        catch (ObjectDisposedException ex)
        {
            throw new OperationCanceledException("Database gate has been disposed.", ex, cancellationToken);
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    _dbGate.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
    }

    private void RevealCanonicalPathInExplorer(string canonicalPath) =>
        StartProcessGuarded(
            new ProcessStartInfo(ExplorerExePath)
            {
                Arguments = $"/select,\"{canonicalPath}\"",
                UseShellExecute = false,
            },
            "Unable to reveal file in Explorer");

    private void StartProcessGuarded(ProcessStartInfo startInfo, string failureContext)
    {
        try
        {
            _startProcess(startInfo);
        }
        catch (Exception ex) when (ex is Win32Exception or COMException or IOException or InvalidOperationException)
        {
            throw new InvalidOperationException($"{failureContext}: {ex.Message}", ex);
        }
    }

    private static void DefaultStartShellProcess(ProcessStartInfo startInfo) =>
        _ = Process.Start(startInfo);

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
