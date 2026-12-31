using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using MyPartner.Core.Bridge;
using MyPartner.Core.Security;
using DrawingColor = System.Drawing.Color;
using WpfIWebView2 = Microsoft.Web.WebView2.Wpf.IWebView2;
using WpfDispatcherObject = System.Windows.Threading.DispatcherObject;

namespace MyPartner.Host.WebView;

/// <summary>
/// Hardened WebView2 host wrapper enforcing local virtual host isolation, strict origin verification,
/// Release browser lockdown, and typed JSON bridge dispatch.
/// </summary>
internal sealed class WebViewBridgeHost : IDisposable
{
    public const string VirtualHostName = "app.mypartner.local";
    public const string VirtualOrigin = "https://app.mypartner.local";

    private static readonly JsonSerializerOptions BridgeJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = null,
    };

    private const int MaxPendingOutboundMessages = 64;
    internal const int MaxInboundWebMessageChars = 2 * 1024 * 1024;

    private readonly WpfIWebView2 _webView;
    private readonly Dispatcher _dispatcher;
    private readonly string _uiDistPath;
    private readonly string _entryHtmlFile;
    private readonly bool _transparentBackground;
    private readonly Func<string, CancellationToken, Task<BridgeResponse>> _handleWebMessageAsync;
    private readonly Func<Task>? _onInitialLoadCompletedAsync;
    private readonly Queue<string> _pendingOutboundJson = new();
    private readonly ConcurrentDictionary<int, Task> _inFlightTasks = new();
    private readonly CancellationTokenSource _disposeCts;

    private CoreWebView2? _core;
    private string _expectedOrigin = VirtualOrigin;
    private Uri _entryUri = new($"{VirtualOrigin}/island.html");
    private int _nextTaskId;
    private bool _isDevServer;
    private bool _initialNavigationCompleted;
    private bool _lowMemoryMode;
    private volatile bool _disposed;

    public WebViewBridgeHost(
        WpfIWebView2 webView,
        string uiDistPath,
        string entryHtmlFile,
        bool transparentBackground,
        Func<string, CancellationToken, Task<BridgeResponse>> handleWebMessageAsync,
        Func<Task>? onInitialLoadCompletedAsync = null,
        CancellationToken shutdownToken = default)
    {
        _webView = webView ?? throw new ArgumentNullException(nameof(webView));
        _dispatcher = (webView as WpfDispatcherObject)?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        _uiDistPath = Path.GetFullPath(uiDistPath);
        _entryHtmlFile = string.IsNullOrWhiteSpace(entryHtmlFile)
            ? throw new ArgumentException("Entry HTML file is required.", nameof(entryHtmlFile))
            : entryHtmlFile.TrimStart('/');
        _transparentBackground = transparentBackground;
        _handleWebMessageAsync = handleWebMessageAsync ?? throw new ArgumentNullException(nameof(handleWebMessageAsync));
        _onInitialLoadCompletedAsync = onInitialLoadCompletedAsync;
        _disposeCts = shutdownToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(shutdownToken)
            : new CancellationTokenSource();
    }

    public string ExpectedOrigin => _expectedOrigin;

    public async Task InitializeAsync(CoreWebView2Environment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (_disposed)
        {
            return;
        }

        (_entryUri, _expectedOrigin, _isDevServer) = ResolveEntryTarget(_entryHtmlFile);

        _webView.AllowExternalDrop = false;
        DrawingColor bgColor = _transparentBackground
            ? DrawingColor.Transparent
            : DrawingColor.FromArgb(255, 9, 9, 11);
        _webView.DefaultBackgroundColor = bgColor;

        await _webView.EnsureCoreWebView2Async(environment);
        if (_disposed)
        {
            return;
        }

        // Apply again post-initialization so WebView2CompositionControl never retains an opaque frame.
        _webView.DefaultBackgroundColor = bgColor;

        _core = _webView.CoreWebView2;
        if (!_isDevServer)
        {
            if (!Directory.Exists(_uiDistPath))
            {
                throw new DirectoryNotFoundException($"Compiled UI bundle directory was not found: '{_uiDistPath}'.");
            }

            _core.SetVirtualHostNameToFolderMapping(
                VirtualHostName,
                _uiDistPath,
                CoreWebView2HostResourceAccessKind.Deny);
        }

        ConfigureSecuritySettings(_core.Settings);
        ApplyLowMemoryModeCore();

        _core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        _core.NavigationStarting += OnNavigationStarting;
        _core.FrameNavigationStarting += OnFrameNavigationStarting;
        _core.DownloadStarting += OnDownloadStarting;
        _core.WebResourceRequested += OnWebResourceRequested;
        _core.NewWindowRequested += OnNewWindowRequested;
        _core.PermissionRequested += OnPermissionRequested;
        _core.WebMessageReceived += OnWebMessageReceived;
        _core.NavigationCompleted += OnNavigationCompleted;

        _core.Navigate(_entryUri.AbsoluteUri);
    }

    /// <summary>
    /// Hints Chromium WebView2 processes to trim idle/background working-set pages without suspending scripts.
    /// </summary>
    public void SetLowMemoryMode(bool lowMemory)
    {
        if (_disposed)
        {
            return;
        }

        _lowMemoryMode = lowMemory;
        if (_dispatcher.CheckAccess())
        {
            ApplyLowMemoryModeCore();
        }
        else
        {
            _ = _dispatcher.BeginInvoke(ApplyLowMemoryModeCore);
        }
    }

    private void ApplyLowMemoryModeCore()
    {
        if (_disposed || _core is null)
        {
            return;
        }

        try
        {
            CoreWebView2MemoryUsageTargetLevel target = _lowMemoryMode
                ? CoreWebView2MemoryUsageTargetLevel.Low
                : CoreWebView2MemoryUsageTargetLevel.Normal;
            if (_core.MemoryUsageTargetLevel != target)
            {
                _core.MemoryUsageTargetLevel = target;
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ObjectDisposedException or InvalidOperationException)
        {
            // Ignore if WebView2 process has already torn down.
        }
    }

    /// <summary>
    /// Pushes a typed host message (<c>{ type, payload }</c>) to the hosted WebView2 UI.
    /// </summary>
    public void PostPushMessage(string type, object payload)
    {
        if (_disposed || string.IsNullOrWhiteSpace(type))
        {
            return;
        }

        string json = JsonSerializer.Serialize(new { type, payload }, BridgeJsonOptions);
        PostRawJson(json);
    }

    internal static (Uri EntryUri, string ExpectedOrigin, bool IsDevServer) ResolveEntryTarget(string entryHtmlFile)
    {
        string normalizedEntry = entryHtmlFile.TrimStart('/');
#if DEBUG
        string? devUrl = Environment.GetEnvironmentVariable("MYPARTNER_DEV_URL");
        if (!string.IsNullOrWhiteSpace(devUrl) &&
            Uri.TryCreate(devUrl.Trim(), UriKind.Absolute, out Uri? parsed) &&
            (string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) &&
            parsed.IsLoopback)
        {
            string authorityOrigin = parsed.GetLeftPart(UriPartial.Authority);
            return (new Uri($"{authorityOrigin}/{normalizedEntry}", UriKind.Absolute), authorityOrigin, true);
        }
#endif
        return (new Uri($"{VirtualOrigin}/{normalizedEntry}", UriKind.Absolute), VirtualOrigin, false);
    }

    private static void ConfigureSecuritySettings(CoreWebView2Settings settings)
    {
        settings.AreHostObjectsAllowed = false;
        settings.IsWebMessageEnabled = true;
        settings.IsScriptEnabled = true;
        settings.IsBuiltInErrorPageEnabled = false;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsPinchZoomEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;

#if !DEBUG
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
#endif
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!BridgeSecurityGuard.IsTrustedSource(e.Uri, _expectedOrigin))
        {
            e.Cancel = true;
        }
    }

    private void OnFrameNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!BridgeSecurityGuard.IsTrustedSource(e.Uri, _expectedOrigin))
        {
            e.Cancel = true;
        }
    }

    private static void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        e.Cancel = true;
        e.Handled = true;
    }

    internal static bool IsAllowedWebResourceUri(string? uri, string expectedOrigin, bool allowLoopbackWebSocket = false)
    {
        if (BridgeSecurityGuard.IsTrustedSource(uri, expectedOrigin))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(uri) &&
            Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed))
        {
            if (string.Equals(parsed.Scheme, "data", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(parsed.Scheme, "blob", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (allowLoopbackWebSocket &&
                parsed.IsLoopback &&
                (string.Equals(parsed.Scheme, "ws", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(parsed.Scheme, "wss", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (_core is null || IsAllowedWebResourceUri(e.Request.Uri, _expectedOrigin, allowLoopbackWebSocket: _isDevServer))
        {
            return;
        }

        e.Response = _core.Environment.CreateWebResourceResponse(null, 403, "Forbidden", "Content-Type: text/plain");
    }

    private static void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
    }

    private static void OnPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        e.State = CoreWebView2PermissionState.Deny;
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        // Strict origin verification BEFORE parsing or dispatching any IPC envelope.
        if (!BridgeSecurityGuard.IsTrustedSource(e.Source, _expectedOrigin))
        {
            return;
        }

        string rawJson;
        try
        {
            rawJson = e.WebMessageAsJson;
        }
        catch (Exception ex) when (ex is ArgumentException or ObjectDisposedException or System.Runtime.InteropServices.COMException)
        {
            // WebView2 message properties can throw if the host is tearing down or payload isn't JSON.
            return;
        }

        _ = TrackAndHandleWebMessageAsync(rawJson);
    }

    internal Task TrackAndHandleWebMessageAsync(string rawJson) =>
        TrackTask(token => ProcessWebMessageAsync(rawJson, token));

    private async Task ProcessWebMessageAsync(string rawJson, CancellationToken cancellationToken)
    {
        try
        {
            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (rawJson.Length > MaxInboundWebMessageChars)
            {
                BridgeResponse tooLarge = BridgeResponse.Failure(
                    id: null,
                    type: "bridge:error",
                    errorCode: "payload_too_large",
                    errorMessage: "Bridge message exceeds maximum allowed size.");
                PostRawJson(JsonSerializer.Serialize(tooLarge, BridgeJsonOptions));
                return;
            }

            BridgeResponse response = await _handleWebMessageAsync(rawJson, cancellationToken).ConfigureAwait(false);
            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            string responseJson = JsonSerializer.Serialize(response, BridgeJsonOptions);
            PostRawJson(responseJson);
        }
        catch (OperationCanceledException)
        {
            // Host is shutting down.
        }
        catch (ObjectDisposedException)
        {
            // Host or bridge disposed concurrently.
        }
        catch (Exception ex)
        {
            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                string? id = null;
                string type = "bridge:error";
                if (!string.IsNullOrEmpty(rawJson) &&
                    BridgeEnvelope.TryParse(rawJson, out BridgeEnvelope? parsed, out _) &&
                    parsed is not null)
                {
                    id = parsed.Id;
                    type = parsed.Type;
                }

                Debug.WriteLine($"WebView bridge dispatch exception: {ex.Message}");
                BridgeResponse fallback = BridgeResponse.Failure(
                    id: id,
                    type: type,
                    errorCode: "host_error",
                    errorMessage: "An internal host error occurred.");
                string responseJson = JsonSerializer.Serialize(fallback, BridgeJsonOptions);
                PostRawJson(responseJson);
            }
            catch (Exception innerEx)
            {
                Debug.WriteLine($"WebView fallback error response failed: {innerEx.Message}");
            }
        }
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_disposed || !e.IsSuccess || _core is null)
        {
            return;
        }

        if (!BridgeSecurityGuard.IsTrustedSource(_core.Source, _expectedOrigin))
        {
            return;
        }

        _ = _dispatcher.BeginInvoke(DispatcherPriority.Background, new Func<Task>(() =>
            TrackTask(async token =>
            {
                try
                {
                    if (_disposed || _core is null || token.IsCancellationRequested)
                    {
                        return;
                    }

                    _initialNavigationCompleted = true;
                    FlushPendingOutbound();

                    if (_onInitialLoadCompletedAsync is not null)
                    {
                        await _onInitialLoadCompletedAsync();
                    }
                }
                catch (OperationCanceledException)
                {
                    // Host is shutting down.
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"WebView initial load callback failed: {ex.Message}");
                }
            })));
    }

    private Task TrackTask(Func<CancellationToken, Task> operation)
    {
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        int id = Interlocked.Increment(ref _nextTaskId);
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _inFlightTasks[id] = tcs.Task;

        CancellationToken token;
        try
        {
            token = _disposeCts.Token;
        }
        catch (ObjectDisposedException)
        {
            _ = _inFlightTasks.TryRemove(id, out _);
            tcs.TrySetResult();
            return Task.CompletedTask;
        }

        return ExecuteTrackedAsync(id, tcs, operation, token);
    }

    private async Task ExecuteTrackedAsync(
        int id,
        TaskCompletionSource tcs,
        Func<CancellationToken, Task> operation,
        CancellationToken token)
    {
        try
        {
            if (_disposed || token.IsCancellationRequested)
            {
                return;
            }

            await operation(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Host is shutting down.
        }
        finally
        {
            _ = _inFlightTasks.TryRemove(id, out _);
            tcs.TrySetResult();
        }
    }

    internal bool WaitForInFlightDrain(TimeSpan timeout)
    {
        if (_inFlightTasks.IsEmpty)
        {
            return true;
        }

        var sw = Stopwatch.StartNew();
        while (!_inFlightTasks.IsEmpty)
        {
            Task[] snapshot = [.. _inFlightTasks.Values];
            if (snapshot.Length == 0)
            {
                return true;
            }

            TimeSpan remaining = timeout - sw.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                return false;
            }

            try
            {
                if (!Task.WhenAll(snapshot).Wait(remaining))
                {
                    return false;
                }
            }
            catch (Exception ex) when (ex is AggregateException or OperationCanceledException or ObjectDisposedException)
            {
                // Completed with cancellation or disposal.
            }
        }

        return true;
    }

    private void PostRawJson(string json)
    {
        if (_disposed)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _ = _dispatcher.BeginInvoke(() => PostRawJson(json));
            return;
        }

        if (_disposed)
        {
            return;
        }

        if (_core is null || !_initialNavigationCompleted)
        {
            if (_pendingOutboundJson.Count >= MaxPendingOutboundMessages)
            {
                _pendingOutboundJson.Dequeue();
            }

            _pendingOutboundJson.Enqueue(json);
            return;
        }

        try
        {
            _core.PostWebMessageAsJson(json);
        }
        catch (ObjectDisposedException)
        {
            // Window closed while posting.
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // WebView2 process exited during shutdown.
        }
    }

    private void FlushPendingOutbound()
    {
        if (_core is null || !_initialNavigationCompleted)
        {
            return;
        }

        while (_pendingOutboundJson.Count > 0)
        {
            string next = _pendingOutboundJson.Dequeue();
            try
            {
                _core.PostWebMessageAsJson(next);
            }
            catch (Exception ex) when (ex is ObjectDisposedException or System.Runtime.InteropServices.COMException)
            {
                _pendingOutboundJson.Clear();
                break;
            }
        }
    }

    public void Dispose() => Dispose(fastShutdown: false);

    public void Dispose(bool fastShutdown)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _disposeCts.Cancel();
        _pendingOutboundJson.Clear();

        if (_core is not null)
        {
            _core.NavigationStarting -= OnNavigationStarting;
            _core.FrameNavigationStarting -= OnFrameNavigationStarting;
            _core.DownloadStarting -= OnDownloadStarting;
            _core.WebResourceRequested -= OnWebResourceRequested;
            _core.NewWindowRequested -= OnNewWindowRequested;
            _core.PermissionRequested -= OnPermissionRequested;
            _core.WebMessageReceived -= OnWebMessageReceived;
            _core.NavigationCompleted -= OnNavigationCompleted;
            _core = null;
        }

        if (!fastShutdown)
        {
            bool drained = WaitForInFlightDrain(TimeSpan.FromMilliseconds(1500));
            if (drained)
            {
                _disposeCts.Dispose();
            }
        }

        (_webView as IDisposable)?.Dispose();
    }
}
