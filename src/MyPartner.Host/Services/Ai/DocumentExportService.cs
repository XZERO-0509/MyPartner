using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using MyPartner.Core.Ai;
using MyPartner.Core.Export;
using WpfWebView2 = Microsoft.Web.WebView2.Wpf.WebView2;

namespace MyPartner.Host.Services.Ai;

/// <summary>
/// Exports AI Studio documents to native <c>.pdf</c> (script-disabled WebView2 PrintToPdf),
/// <c>.docx</c> (OpenXML), and <c>.xlsx</c> (OpenXML with CWE-1236 injection neutralization)
/// strictly via native <see cref="SaveFileDialog"/>.
/// </summary>
internal sealed class DocumentExportService
{
    private readonly Dispatcher _dispatcher;
    private readonly Func<CoreWebView2Environment?> _getWebViewEnvironment;
    private readonly Func<Window?> _getDialogOwner;

    public DocumentExportService(
        Dispatcher dispatcher,
        Func<CoreWebView2Environment?> getWebViewEnvironment,
        Func<Window?> getDialogOwner)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _getWebViewEnvironment = getWebViewEnvironment ?? throw new ArgumentNullException(nameof(getWebViewEnvironment));
        _getDialogOwner = getDialogOwner ?? throw new ArgumentNullException(nameof(getDialogOwner));
    }

    public async Task<AiExportResult> ExportWithSaveDialogAsync(
        AiExportDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string format = request.Format.ToLowerInvariant();
        if (format is not ("pdf" or "docx" or "xlsx" or "srt"))
        {
            throw new ArgumentException($"Unsupported export format '{request.Format}'.", nameof(request));
        }

        string? outputPath = await _dispatcher.InvokeAsync(() => ShowSaveDialog(request.Title, format), DispatcherPriority.Normal, cancellationToken).Task.ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return new AiExportResult(Cancelled: true, Success: true, SavedPath: null, Format: format);
        }

        switch (format)
        {
            case "docx":
            {
                byte[] bytes = WordExportBuilder.BuildDocxBytes(request.Title, request.Content, request.Citations);
                await File.WriteAllBytesAsync(outputPath, bytes, cancellationToken).ConfigureAwait(false);
                break;
            }
            case "xlsx":
            {
                byte[] bytes = ExcelExportBuilder.BuildXlsxBytes(request.Title, request.Content, request.Sheets);
                await File.WriteAllBytesAsync(outputPath, bytes, cancellationToken).ConfigureAwait(false);
                break;
            }
            case "pdf":
            {
                string printHtml = PdfHtmlBuilder.BuildPrintHtml(request.Title, request.Content, request.Citations);
                await RenderHtmlToPdfViaLockedWebViewAsync(printHtml, outputPath, cancellationToken).ConfigureAwait(false);
                break;
            }
            case "srt":
            {
                await File.WriteAllTextAsync(
                    outputPath,
                    request.Content ?? string.Empty,
                    new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                    cancellationToken).ConfigureAwait(false);
                break;
            }
        }

        return new AiExportResult(Cancelled: false, Success: true, SavedPath: outputPath, Format: format);
    }

    private string? ShowSaveDialog(string title, string format)
    {
        string safeBase = SanitizeFileName(string.IsNullOrWhiteSpace(title) ? "MyPartner-Document" : title);
        (string filter, string ext) = format switch
        {
            "pdf" => ("PDF Document (*.pdf)|*.pdf", ".pdf"),
            "docx" => ("Word Document (*.docx)|*.docx", ".docx"),
            "srt" => ("SubRip Subtitle (*.srt)|*.srt", ".srt"),
            _ => ("Excel Workbook (*.xlsx)|*.xlsx", ".xlsx"),
        };

        var dialog = new SaveFileDialog
        {
            Title = $"Export to {format.ToUpperInvariant()}",
            Filter = filter,
            DefaultExt = ext,
            AddExtension = true,
            FileName = safeBase + ext,
            OverwritePrompt = true,
        };

        Window? owner = _getDialogOwner();
        return (owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == true
            ? dialog.FileName
            : null;
    }

    private async Task RenderHtmlToPdfViaLockedWebViewAsync(
        string html,
        string outputPath,
        CancellationToken cancellationToken)
    {
        CoreWebView2Environment? env = _getWebViewEnvironment();
        if (env is null)
        {
            throw new InvalidOperationException("WebView2 environment is not initialized for PDF export.");
        }

        await _dispatcher.InvokeAsync(async () =>
        {
            // Host offscreen cleanly inside an invisible non-activated 1x1 tool window so WebView2 initializes deterministically.
            var hostWindow = new Window
            {
                Width = 800,
                Height = 1100,
                Left = -32000,
                Top = -32000,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                ShowActivated = false,
                Visibility = Visibility.Hidden,
            };

            using var webView = new WpfWebView2();
            hostWindow.Content = webView;
            hostWindow.Show();

            try
            {
                await webView.EnsureCoreWebView2Async(env);
                CoreWebView2 core = webView.CoreWebView2;

                // Strictly disable JS execution, host objects, and external navigation before loading generated HTML.
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsScriptEnabled = false;
                core.Settings.IsWebMessageEnabled = false;
                core.Settings.AreDefaultScriptDialogsEnabled = false;
                core.NavigationStarting += static (_, args) =>
                {
                    if (!args.Uri.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase) &&
                        !args.Uri.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase))
                    {
                        args.Cancel = true;
                    }
                };

                var navTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                core.NavigationCompleted += (_, args) =>
                {
                    if (args.IsSuccess)
                    {
                        navTcs.TrySetResult();
                    }
                    else
                    {
                        navTcs.TrySetException(new InvalidOperationException($"PDF print layout failed ({args.WebErrorStatus})."));
                    }
                };

                using var reg = cancellationToken.Register(() => navTcs.TrySetCanceled(cancellationToken));
                core.NavigateToString(html);
                await navTcs.Task;

                CoreWebView2PrintSettings printSettings = env.CreatePrintSettings();
                printSettings.Orientation = CoreWebView2PrintOrientation.Portrait;
                printSettings.ShouldPrintBackgrounds = true;
                printSettings.ShouldPrintHeaderAndFooter = false;
                printSettings.MarginTop = 0.4;
                printSettings.MarginBottom = 0.4;
                printSettings.MarginLeft = 0.4;
                printSettings.MarginRight = 0.4;

                bool printed = await core.PrintToPdfAsync(outputPath, printSettings);
                if (!printed)
                {
                    throw new IOException("WebView2 PrintToPdfAsync returned false.");
                }
            }
            finally
            {
                hostWindow.Close();
            }
        }, DispatcherPriority.Normal, cancellationToken).Task.Unwrap().ConfigureAwait(false);
    }

    private static string SanitizeFileName(string raw)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string cleaned = new(raw.Where(c => !invalid.Contains(c)).ToArray());
        cleaned = cleaned.Trim();
        return cleaned.Length == 0 ? "MyPartner-Document" : (cleaned.Length > 64 ? cleaned[..64] : cleaned);
    }
}
