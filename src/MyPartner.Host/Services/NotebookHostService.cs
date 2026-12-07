using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MyPartner.Core.Bridge;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;
using FormsOpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace MyPartner.Host.Services;

/// <summary>
/// Manages NotebookLM-style topic notebooks, native local file attachment dialogs,
/// resized cover image encoding, safe shell open/reveal, and bounded text/code preview.
/// </summary>
internal sealed class NotebookHostService : INotebookHostService
{
    private const long MaxTextPreviewBytes = 128 * 1024;
    private static readonly HashSet<string> PreviewableTextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "txt", "md", "markdown", "json", "csv", "tsv", "log",
        "cs", "ts", "tsx", "js", "jsx", "py", "java", "go", "rs",
        "html", "htm", "css", "scss", "xml", "yaml", "yml", "toml", "sql", "sh", "ps1", "ini",
    };

    private static readonly string ExplorerExePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        "explorer.exe");

    private readonly NotebookRepository _repository;
    private readonly Dispatcher _dispatcher;
    private readonly Func<Window?> _getDialogOwner;
    private readonly SemaphoreSlim? _dbGate;

    public NotebookHostService(
        NotebookRepository repository,
        Dispatcher dispatcher,
        Func<Window?> getDialogOwner,
        SemaphoreSlim? dbGate = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _getDialogOwner = getDialogOwner ?? throw new ArgumentNullException(nameof(getDialogOwner));
        _dbGate = dbGate;
    }

    public Task<IReadOnlyList<NotebookSummary>> ListNotebooksAsync(CancellationToken cancellationToken = default) =>
        RunWithDbGateAsync(ct => _repository.ListNotebooksAsync(200, ct), cancellationToken);

    public Task<NotebookDetail?> GetNotebookDetailAsync(string notebookId, CancellationToken cancellationToken = default) =>
        RunWithDbGateAsync(ct => _repository.GetNotebookDetailAsync(notebookId, ct), cancellationToken);

    public Task<NotebookSummary> CreateNotebookAsync(
        string title,
        string? emoji = null,
        string? colorAccent = null,
        CancellationToken cancellationToken = default) =>
        RunWithDbGateAsync(
            ct => _repository.CreateNotebookAsync(title, emoji, coverImageDataUrl: null, colorAccent, pinned: false, ct),
            cancellationToken);

    public Task<NotebookSummary?> UpdateNotebookAsync(
        string notebookId,
        string? title = null,
        string? emoji = null,
        bool clearCover = false,
        bool? pinned = null,
        CancellationToken cancellationToken = default) =>
        RunWithDbGateAsync(
            ct => _repository.UpdateNotebookAsync(notebookId, title, emoji, coverImageDataUrl: null, clearCover, colorAccent: null, pinned, ct),
            cancellationToken);

    public Task<bool> DeleteNotebookAsync(string notebookId, CancellationToken cancellationToken = default) =>
        RunWithDbGateAsync(ct => _repository.DeleteNotebookAsync(notebookId, ct), cancellationToken);

    public async Task<IReadOnlyList<NotebookSourceRecord>> PickAndAddFilesAsync(
        string notebookId,
        CancellationToken cancellationToken = default)
    {
        string[] selectedPaths = await RunOnUiAsync(() =>
        {
            var dialog = new FormsOpenFileDialog
            {
                Title = "Tambah Sumber File ke Notebook Topik",
                Filter = "Semua File (*.*)|*.*|Dokumen & Gambar (*.pdf;*.docx;*.xlsx;*.pptx;*.txt;*.md;*.png;*.jpg)|*.pdf;*.docx;*.xlsx;*.pptx;*.txt;*.md;*.png;*.jpg",
                CheckFileExists = true,
                Multiselect = true,
            };

            Window? owner = _getDialogOwner();
            bool? ok = owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
            return ok == true ? dialog.FileNames : [];
        }, cancellationToken).ConfigureAwait(false);

        if (selectedPaths.Length == 0)
        {
            return [];
        }

        List<NotebookSourceRecord> added = [];
        await RunWithDbGateAsync(async ct =>
        {
            foreach (string raw in selectedPaths)
            {
                PathValidationResult validation = FilePathValidator.ValidateLocalPath(raw);
                if (!validation.IsValid || !File.Exists(validation.CanonicalPath))
                {
                    continue;
                }

                var info = new FileInfo(validation.CanonicalPath);
                NotebookSourceRecord record = await _repository.AddFileSourceAsync(
                    notebookId,
                    validation.CanonicalPath,
                    info.Name,
                    info.Length,
                    info.Extension,
                    ct).ConfigureAwait(false);
                added.Add(record);
            }
        }, cancellationToken).ConfigureAwait(false);

        return added;
    }

    public Task<NotebookSourceRecord> AddNoteSourceAsync(
        string notebookId,
        string title,
        string content,
        CancellationToken cancellationToken = default) =>
        RunWithDbGateAsync(ct => _repository.AddNoteSourceAsync(notebookId, title, content, ct), cancellationToken);

    public Task<NotebookSourceRecord?> UpdateNoteSourceAsync(
        string sourceId,
        string? title,
        string? content,
        CancellationToken cancellationToken = default) =>
        RunWithDbGateAsync(ct => _repository.UpdateNoteSourceAsync(sourceId, title, content, ct), cancellationToken);

    public Task<NotebookSourceRecord> AddLinkSourceAsync(
        string notebookId,
        string title,
        string url,
        CancellationToken cancellationToken = default) =>
        RunWithDbGateAsync(ct => _repository.AddLinkSourceAsync(notebookId, title, url, ct), cancellationToken);

    public Task<bool> DeleteSourceAsync(string sourceId, CancellationToken cancellationToken = default) =>
        RunWithDbGateAsync(ct => _repository.DeleteSourceAsync(sourceId, ct), cancellationToken);

    public async Task<string> OpenSourceAsync(string sourceId, CancellationToken cancellationToken = default)
    {
        NotebookSourceRecord? source = await RunWithDbGateAsync(ct => _repository.GetSourceByIdAsync(sourceId, ct), cancellationToken)
            .ConfigureAwait(false);
        if (source is null)
        {
            throw new ArgumentException($"Source '{sourceId}' not found.", nameof(sourceId));
        }

        if (source.Kind == "link" && !string.IsNullOrWhiteSpace(source.Url) && BridgeSecurityGuard.IsAllowedExternalLink(source.Url))
        {
            _ = Process.Start(new ProcessStartInfo(source.Url) { UseShellExecute = true });
            return "OpenExternal";
        }

        if (source.Kind != "file" || string.IsNullOrWhiteSpace(source.FilePath))
        {
            return "None";
        }

        PathValidationResult validation = FilePathValidator.ValidateLocalPath(source.FilePath);
        if (!validation.IsValid)
        {
            throw new ArgumentException(validation.RejectionReason ?? "Invalid local file path.", nameof(sourceId));
        }

        FileOpenAction action = FilePathValidator.DetermineOpenAction(validation.CanonicalPath);
        switch (action)
        {
            case FileOpenAction.Missing:
                return "Missing";

            case FileOpenAction.RevealInExplorer:
                _ = Process.Start(new ProcessStartInfo(ExplorerExePath, $"/select,\"{validation.CanonicalPath}\"")
                {
                    UseShellExecute = false,
                });
                return "RevealInExplorer";

            case FileOpenAction.OpenDirect:
                _ = Process.Start(new ProcessStartInfo(validation.CanonicalPath) { UseShellExecute = true });
                return "OpenDirect";

            default:
                return "Missing";
        }
    }

    public async Task RevealSourceAsync(string sourceId, CancellationToken cancellationToken = default)
    {
        NotebookSourceRecord? source = await RunWithDbGateAsync(ct => _repository.GetSourceByIdAsync(sourceId, ct), cancellationToken)
            .ConfigureAwait(false);
        if (source?.Kind != "file" || string.IsNullOrWhiteSpace(source.FilePath))
        {
            return;
        }

        PathValidationResult validation = FilePathValidator.ValidateLocalPath(source.FilePath);
        if (!validation.IsValid || !File.Exists(validation.CanonicalPath))
        {
            return;
        }

        _ = Process.Start(new ProcessStartInfo(ExplorerExePath, $"/select,\"{validation.CanonicalPath}\"")
        {
            UseShellExecute = false,
        });
    }

    public async Task<NotebookSummary?> PickCoverImageAsync(
        string notebookId,
        CancellationToken cancellationToken = default)
    {
        string? dataUrl = await RunOnUiAsync<string?>(() =>
        {
            var dialog = new FormsOpenFileDialog
            {
                Title = "Pilih Gambar Sampul Notebook",
                Filter = "Gambar (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp",
                CheckFileExists = true,
                Multiselect = false,
            };

            Window? owner = _getDialogOwner();
            bool? ok = owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
            if (ok != true || string.IsNullOrWhiteSpace(dialog.FileName))
            {
                return null;
            }

            return EncodeCoverThumbnailDataUrl(dialog.FileName);
        }, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(dataUrl))
        {
            return await RunWithDbGateAsync(ct => _repository.GetNotebookSummaryAsync(notebookId, ct), cancellationToken)
                .ConfigureAwait(false);
        }

        return await RunWithDbGateAsync(
            ct => _repository.UpdateNotebookAsync(
                notebookId,
                title: null,
                emoji: null,
                coverImageDataUrl: dataUrl,
                clearCover: false,
                colorAccent: null,
                pinned: null,
                ct),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<NotebookFilePreview> ReadPreviewAsync(string sourceId, CancellationToken cancellationToken = default)
    {
        NotebookSourceRecord? source = await RunWithDbGateAsync(ct => _repository.GetSourceByIdAsync(sourceId, ct), cancellationToken)
            .ConfigureAwait(false);
        if (source is null)
        {
            return new NotebookFilePreview(sourceId, "Tidak ditemukan", null, Supported: false, Truncated: false, "Sumber tidak ditemukan.");
        }

        if (source.Kind == "note")
        {
            return new NotebookFilePreview(source.Id, source.Title, source.NoteContent ?? string.Empty, Supported: true, Truncated: false);
        }

        if (source.Kind != "file" || string.IsNullOrWhiteSpace(source.FilePath))
        {
            return new NotebookFilePreview(source.Id, source.Title, null, Supported: false, Truncated: false, "Pratinjau teks hanya tersedia untuk catatan & file teks/kode.");
        }

        string ext = (source.FileExt ?? Path.GetExtension(source.FilePath)).TrimStart('.');
        if (!PreviewableTextExtensions.Contains(ext))
        {
            return new NotebookFilePreview(source.Id, source.Title, null, Supported: false, Truncated: false, $"File .{ext.ToUpperInvariant()} dapat dibuka langsung dengan klik tombol \"Buka File\".");
        }

        PathValidationResult validation = FilePathValidator.ValidateLocalPath(source.FilePath);
        if (!validation.IsValid || !File.Exists(validation.CanonicalPath))
        {
            return new NotebookFilePreview(source.Id, source.Title, null, Supported: false, Truncated: false, "File tidak lagi ditemukan di lokasi asli.");
        }

        await using var fs = new FileStream(validation.CanonicalPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        long totalLen = fs.Length;
        bool truncated = totalLen > MaxTextPreviewBytes;
        int toRead = (int)Math.Min(totalLen, MaxTextPreviewBytes);
        byte[] buffer = new byte[toRead];
        int readTotal = 0;
        while (readTotal < toRead)
        {
            int n = await fs.ReadAsync(buffer.AsMemory(readTotal, toRead - readTotal), cancellationToken).ConfigureAwait(false);
            if (n <= 0)
            {
                break;
            }

            readTotal += n;
        }

        string text = Encoding.UTF8.GetString(buffer, 0, readTotal);
        return new NotebookFilePreview(source.Id, source.Title, text, Supported: true, Truncated: truncated);
    }

    private static string? EncodeCoverThumbnailDataUrl(string filePath)
    {
        try
        {
            PathValidationResult validation = FilePathValidator.ValidateLocalPath(filePath);
            if (!validation.IsValid || !File.Exists(validation.CanonicalPath))
            {
                return null;
            }

            byte[] raw = File.ReadAllBytes(validation.CanonicalPath);
            using var ms = new MemoryStream(raw);
            var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            BitmapSource frame = decoder.Frames[0];

            const double maxDim = 640.0;
            double scale = Math.Min(1.0, Math.Min(maxDim / frame.PixelWidth, maxDim / frame.PixelHeight));
            BitmapSource scaled = scale < 1.0
                ? new TransformedBitmap(frame, new ScaleTransform(scale, scale))
                : frame;

            var encoder = new JpegBitmapEncoder { QualityLevel = 82 };
            encoder.Frames.Add(BitmapFrame.Create(scaled));
            using var outStream = new MemoryStream();
            encoder.Save(outStream);
            return $"data:image/jpeg;base64,{Convert.ToBase64String(outStream.ToArray())}";
        }
        catch
        {
            return null;
        }
    }

    private async Task<T> RunOnUiAsync<T>(Func<T> func, CancellationToken ct)
    {
        if (_dispatcher.CheckAccess())
        {
            return func();
        }

        return await _dispatcher.InvokeAsync(func, DispatcherPriority.Normal, ct).Task.ConfigureAwait(false);
    }

    private async Task<T> RunWithDbGateAsync<T>(Func<CancellationToken, Task<T>> op, CancellationToken ct)
    {
        if (_dbGate is null)
        {
            return await op(ct).ConfigureAwait(false);
        }

        await _dbGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await op(ct).ConfigureAwait(false);
        }
        finally
        {
            _dbGate.Release();
        }
    }

    private async Task RunWithDbGateAsync(Func<CancellationToken, Task> op, CancellationToken ct)
    {
        if (_dbGate is null)
        {
            await op(ct).ConfigureAwait(false);
            return;
        }

        await _dbGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await op(ct).ConfigureAwait(false);
        }
        finally
        {
            _dbGate.Release();
        }
    }
}
