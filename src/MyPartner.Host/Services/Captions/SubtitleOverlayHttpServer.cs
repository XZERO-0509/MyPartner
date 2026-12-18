using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using MyPartner.Core.Captions;

namespace MyPartner.Host.Services.Captions;

/// <summary>
/// Localhost-only HTTP + Server-Sent Events (SSE) overlay server providing a 100% transparent,
/// Spotify-lyrics-animated Browser Source compatible with OBS Studio, TikTok LIVE Studio, YouTube Live,
/// Streamlabs, and Prism Live without requiring chroma-key.
/// </summary>
internal sealed class SubtitleOverlayHttpServer : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private sealed class SseClient : IDisposable
    {
        public SseClient(Guid id, HttpListenerResponse response)
        {
            Id = id;
            Response = response;
            Stream = response.OutputStream;
        }

        public Guid Id { get; }
        public HttpListenerResponse Response { get; }
        public Stream Stream { get; }
        public SemaphoreSlim WriteLock { get; } = new(1, 1);

        public void Dispose()
        {
            try { Response.Close(); } catch { }
            WriteLock.Dispose();
        }
    }

    private readonly object _stateLock = new();
    private readonly ConcurrentDictionary<Guid, SseClient> _clients = new();
    private readonly List<CaptionLineEntry> _recentLines = [];

    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;
    private Timer? _keepAliveTimer;
    private int _boundPort;
    private CaptionOverlayStyle _style = CaptionOverlayStyle.Default;
    private bool _isRunning;
    private string _detectedLanguage = "auto";
    private bool _disposed;

    public event Action<int>? ClientCountChanged;

    public int Port
    {
        get
        {
            lock (_stateLock)
            {
                return _boundPort;
            }
        }
    }

    public string OverlayUrl
    {
        get
        {
            int port = Port;
            return port > 0 ? $"http://127.0.0.1:{port}/subtitle-overlay" : string.Empty;
        }
    }

    public int ConnectedClientCount => _clients.Count;

    public string EnsureStarted(int preferredPort = 18765)
    {
        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_listener is not null && _listener.IsListening && _boundPort > 0)
            {
                return $"http://127.0.0.1:{_boundPort}/subtitle-overlay";
            }

            int startPort = preferredPort is >= 1024 and <= 65500 ? preferredPort : 18765;
            HttpListener? boundListener = null;
            int boundPort = 0;

            for (int candidate = startPort; candidate <= startPort + 20; candidate++)
            {
                var attempt = new HttpListener();
                attempt.Prefixes.Add($"http://127.0.0.1:{candidate}/");
                try
                {
                    attempt.Start();
                    boundListener = attempt;
                    boundPort = candidate;
                    break;
                }
                catch (HttpListenerException)
                {
                    attempt.Close();
                }
            }

            if (boundListener is null)
            {
                // Fallback to port 0-equivalent high ephemeral scan if all default candidates are occupied.
                for (int candidate = 49152; candidate <= 49172; candidate++)
                {
                    var attempt = new HttpListener();
                    attempt.Prefixes.Add($"http://127.0.0.1:{candidate}/");
                    try
                    {
                        attempt.Start();
                        boundListener = attempt;
                        boundPort = candidate;
                        break;
                    }
                    catch (HttpListenerException)
                    {
                        attempt.Close();
                    }
                }
            }

            if (boundListener is null)
            {
                throw new InvalidOperationException("Unable to bind localhost HTTP port for OBS Subtitle Overlay.");
            }

            _listener = boundListener;
            _boundPort = boundPort;
            _cts = new CancellationTokenSource();
            _acceptTask = Task.Run(() => AcceptLoopAsync(boundListener, _cts.Token));
            _keepAliveTimer ??= new Timer(static state => ((SubtitleOverlayHttpServer)state!).SendKeepAlive(), this, TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(12));

            return $"http://127.0.0.1:{_boundPort}/subtitle-overlay";
        }
    }

    public void UpdateRuntimeState(CaptionOverlayStyle style, bool isRunning, string detectedLanguage)
    {
        string json;
        lock (_stateLock)
        {
            _style = style.Normalize();
            _isRunning = isRunning;
            _detectedLanguage = string.IsNullOrWhiteSpace(detectedLanguage) ? "auto" : detectedLanguage;
            json = JsonSerializer.Serialize(new
            {
                style = _style,
                isRunning = _isRunning,
                detectedLanguage = _detectedLanguage,
            }, JsonOptions);
        }

        BroadcastSseEvent("style", json);
    }

    public void PushCaptionLine(CaptionLineEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_stateLock)
        {
            int idx = _recentLines.FindIndex(l => string.Equals(l.Id, entry.Id, StringComparison.Ordinal));
            if (idx >= 0)
            {
                _recentLines[idx] = entry;
            }
            else
            {
                _recentLines.Add(entry);
                while (_recentLines.Count > 12)
                {
                    _recentLines.RemoveAt(0);
                }
            }
        }

        string json = JsonSerializer.Serialize(entry, JsonOptions);
        BroadcastSseEvent("line", json);
    }

    public void ClearLines()
    {
        lock (_stateLock)
        {
            _recentLines.Clear();
        }

        BroadcastSseEvent("clear", "{}");
    }

    private async Task AcceptLoopAsync(HttpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await listener.GetContextAsync().WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            _ = Task.Run(() => HandleRequestAsync(ctx, ct), ct);
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        string path = ctx.Request.Url?.AbsolutePath ?? "/";
        if (string.Equals(path, "/events", StringComparison.OrdinalIgnoreCase))
        {
            await HandleSseClientAsync(ctx, ct).ConfigureAwait(false);
            return;
        }

        if (string.Equals(path, "/state", StringComparison.OrdinalIgnoreCase))
        {
            byte[] stateBytes = Encoding.UTF8.GetBytes(BuildFullStateJson());
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json; charset=utf-8";
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.Headers["Access-Control-Allow-Origin"] = "*";
            ctx.Response.ContentLength64 = stateBytes.Length;
            await ctx.Response.OutputStream.WriteAsync(stateBytes, ct).ConfigureAwait(false);
            ctx.Response.Close();
            return;
        }

        if (string.Equals(path, "/", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(path, "/subtitle-overlay", StringComparison.OrdinalIgnoreCase))
        {
            byte[] htmlBytes = Encoding.UTF8.GetBytes(OverlayHtmlDocument);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.ContentLength64 = htmlBytes.Length;
            await ctx.Response.OutputStream.WriteAsync(htmlBytes, ct).ConfigureAwait(false);
            ctx.Response.Close();
            return;
        }

        ctx.Response.StatusCode = 404;
        ctx.Response.Close();
    }

    private async Task HandleSseClientAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        ctx.Response.StatusCode = 200;
        ctx.Response.SendChunked = true;
        ctx.Response.ContentType = "text/event-stream; charset=utf-8";
        ctx.Response.Headers["Cache-Control"] = "no-cache";
        ctx.Response.Headers["Connection"] = "keep-alive";
        ctx.Response.Headers["Access-Control-Allow-Origin"] = "*";

        var client = new SseClient(Guid.NewGuid(), ctx.Response);
        _clients[client.Id] = client;
        NotifyClientCountChanged();

        string initPayload = BuildFullStateJson();
        if (!await TryWriteSseAsync(client, "state", initPayload).ConfigureAwait(false))
        {
            RemoveClient(client.Id);
            return;
        }

        try
        {
            await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Server shutting down.
        }
        finally
        {
            RemoveClient(client.Id);
        }
    }

    private string BuildFullStateJson()
    {
        lock (_stateLock)
        {
            return JsonSerializer.Serialize(new
            {
                style = _style,
                isRunning = _isRunning,
                detectedLanguage = _detectedLanguage,
                lines = _recentLines.ToArray(),
            }, JsonOptions);
        }
    }

    private void BroadcastSseEvent(string eventName, string jsonData)
    {
        if (_clients.IsEmpty)
        {
            return;
        }

        foreach (SseClient client in _clients.Values)
        {
            _ = Task.Run(async () =>
            {
                bool ok = await TryWriteSseAsync(client, eventName, jsonData).ConfigureAwait(false);
                if (!ok)
                {
                    RemoveClient(client.Id);
                }
            });
        }
    }

    private void SendKeepAlive()
    {
        if (_clients.IsEmpty || _disposed)
        {
            return;
        }

        byte[] pingBytes = Encoding.UTF8.GetBytes(": keepalive\n\n");
        foreach (SseClient client in _clients.Values)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await client.WriteLock.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        await client.Stream.WriteAsync(pingBytes).ConfigureAwait(false);
                        await client.Stream.FlushAsync().ConfigureAwait(false);
                    }
                    finally
                    {
                        client.WriteLock.Release();
                    }
                }
                catch
                {
                    RemoveClient(client.Id);
                }
            });
        }
    }

    private static async Task<bool> TryWriteSseAsync(SseClient client, string eventName, string jsonData)
    {
        string frame = $"event: {eventName}\ndata: {jsonData}\n\n";
        byte[] bytes = Encoding.UTF8.GetBytes(frame);
        try
        {
            await client.WriteLock.WaitAsync().ConfigureAwait(false);
            try
            {
                await client.Stream.WriteAsync(bytes).ConfigureAwait(false);
                await client.Stream.FlushAsync().ConfigureAwait(false);
                return true;
            }
            finally
            {
                client.WriteLock.Release();
            }
        }
        catch
        {
            return false;
        }
    }

    private void RemoveClient(Guid id)
    {
        if (_clients.TryRemove(id, out SseClient? removed))
        {
            removed.Dispose();
            NotifyClientCountChanged();
        }
    }

    private void NotifyClientCountChanged()
    {
        try
        {
            ClientCountChanged?.Invoke(_clients.Count);
        }
        catch
        {
            // Subscribers handle own UI dispatching.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _keepAliveTimer?.Dispose();
        _keepAliveTimer = null;

        lock (_stateLock)
        {
            try { _cts?.Cancel(); } catch { }
            _cts?.Dispose();
            _cts = null;

            try { _listener?.Stop(); } catch { }
            try { _listener?.Close(); } catch { }
            _listener = null;
        }

        foreach (Guid id in _clients.Keys)
        {
            if (_clients.TryRemove(id, out SseClient? client))
            {
                client.Dispose();
            }
        }

        try { _acceptTask?.Wait(300); } catch { }
    }

    private const string OverlayHtmlDocument = """
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>MyPartner Live Subtitle Overlay</title>
  <style>
    @import url('https://fonts.googleapis.com/css2?family=Plus+Jakarta+Sans:wght@500;600;700;800&display=swap');

    :root {
      --mp-font: 'Plus Jakarta Sans', 'Segoe UI', system-ui, -apple-system, sans-serif;
      --mp-font-size: 38px;
      --mp-highlight: #ffffff;
      --mp-accent: #38bdf8;
      --mp-translation: #e0f2fe;
      --mp-bg-opacity: 0;
      --mp-shadow-alpha: 0.78;
      --mp-align: center;
    }

    * { box-sizing: border-box; }

    html, body {
      margin: 0;
      padding: 0;
      width: 100%;
      height: 100%;
      overflow: hidden;
      background: transparent !important;
      font-family: var(--mp-font);
      -webkit-font-smoothing: antialiased;
      user-select: none;
    }

    body.chroma-green { background: #00ff00 !important; }
    body.chroma-blue { background: #0000ff !important; }

    .stage {
      width: 100%;
      height: 100%;
      display: flex;
      flex-direction: column;
      justify-content: flex-end;
      padding: 36px 56px;
      transition: opacity 420ms cubic-bezier(0.22, 1, 0.36, 1);
    }

    .stage.pos-top { justify-content: flex-start; }
    .stage.pos-center { justify-content: center; }
    .stage.pos-bottom { justify-content: flex-end; }
    .stage.idle-hidden { opacity: 0; }

    .stack {
      display: flex;
      flex-direction: column;
      gap: 12px;
      width: 100%;
      max-width: 1280px;
      margin: 0 auto;
    }

    .stage.align-left .line-card { align-items: flex-start; text-align: left; }
    .stage.align-center .line-card { align-items: center; text-align: center; }
    .stage.align-right .line-card { align-items: flex-end; text-align: right; }

    .stage.theme-spotify .stack.multi-line {
      -webkit-mask-image: linear-gradient(180deg, rgba(0,0,0,0.28) 0%, #000 30%, #000 100%);
      mask-image: linear-gradient(180deg, rgba(0,0,0,0.28) 0%, #000 30%, #000 100%);
    }

    .line-card {
      display: flex;
      flex-direction: column;
      gap: 6px;
      transform-origin: center bottom;
      transition:
        transform 460ms cubic-bezier(0.22, 1, 0.36, 1),
        opacity 420ms cubic-bezier(0.22, 1, 0.36, 1),
        filter 420ms cubic-bezier(0.22, 1, 0.36, 1);
      animation: linePop 360ms cubic-bezier(0.22, 1, 0.36, 1);
    }

    @keyframes linePop {
      0% { opacity: 0; transform: translateY(16px) scale(0.95); }
      100% { opacity: 1; transform: translateY(0) scale(1); }
    }

    .line-card.is-history {
      opacity: 0.44;
      transform: scale(0.90);
    }

    .line-card.is-active {
      opacity: 1;
      transform: scale(1);
    }

    .pill-wrap {
      display: inline-flex;
      flex-direction: column;
      gap: 6px;
      max-width: 100%;
      padding: 8px 18px;
      border-radius: 20px;
      background: rgba(10, 14, 22, var(--mp-bg-opacity));
      transition: background 260ms ease, border-color 260ms ease;
    }

    .stage.theme-minimal .pill-wrap {
      background: rgba(10, 14, 22, max(0.58, var(--mp-bg-opacity)));
      border: 1px solid rgba(255, 255, 255, 0.16);
      box-shadow: 0 12px 32px rgba(0, 0, 0, 0.38);
      padding: 12px 24px;
    }

    .orig-row {
      display: inline-flex;
      align-items: baseline;
      gap: 12px;
      flex-wrap: wrap;
      justify-content: inherit;
    }

    .lang-badge {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      padding: 3px 9px;
      border-radius: 999px;
      font-size: max(11px, calc(var(--mp-font-size) * 0.32));
      font-weight: 800;
      letter-spacing: 0.08em;
      text-transform: uppercase;
      color: #091018;
      background: var(--mp-accent);
      vertical-align: middle;
      transform: translateY(-3px);
      box-shadow: 0 2px 10px rgba(0, 0, 0, 0.35);
    }

    .orig-text {
      font-size: var(--mp-font-size);
      font-weight: 800;
      line-height: 1.24;
      letter-spacing: -0.015em;
      color: var(--mp-highlight);
      text-shadow:
        0 2px 10px rgba(0, 0, 0, var(--mp-shadow-alpha)),
        0 6px 26px rgba(0, 0, 0, calc(var(--mp-shadow-alpha) * 0.72));
      word-break: break-word;
    }

    .line-card.is-history .orig-text {
      font-weight: 700;
    }

    .stage.theme-karaoke .line-card.is-active .orig-text {
      background-image: linear-gradient(
        90deg,
        var(--mp-accent) 0%,
        var(--mp-highlight) 48%,
        rgba(255, 255, 255, 0.42) 52%,
        rgba(255, 255, 255, 0.42) 100%
      );
      background-size: 220% 100%;
      background-position: 100% 0%;
      -webkit-background-clip: text;
      background-clip: text;
      -webkit-text-fill-color: transparent;
      animation: karaokeSweep var(--sweep-ms, 2200ms) linear forwards;
      filter: drop-shadow(0 3px 10px rgba(0, 0, 0, var(--mp-shadow-alpha)));
      text-shadow: none;
    }

    @keyframes karaokeSweep {
      from { background-position: 100% 0%; }
      to { background-position: 0% 0%; }
    }

    .tr-text {
      font-size: max(16px, calc(var(--mp-font-size) * 0.64));
      font-weight: 600;
      line-height: 1.32;
      color: var(--mp-translation);
      opacity: 0.94;
      text-shadow:
        0 2px 8px rgba(0, 0, 0, var(--mp-shadow-alpha)),
        0 4px 18px rgba(0, 0, 0, calc(var(--mp-shadow-alpha) * 0.65));
      transition: opacity 280ms ease;
    }

    .line-card.is-history .tr-text {
      opacity: 0.68;
    }
  </style>
</head>
<body>
  <div id="stage" class="stage pos-bottom align-center theme-spotify idle-hidden">
    <div id="stack" class="stack"></div>
  </div>
  <script>
    (function () {
      const params = new URLSearchParams(window.location.search);
      const chroma = (params.get('chroma') || '').toLowerCase();
      if (chroma === 'green') document.body.classList.add('chroma-green');
      if (chroma === 'blue') document.body.classList.add('chroma-blue');

      const stage = document.getElementById('stage');
      const stack = document.getElementById('stack');

      let currentStyle = {
        theme: 'spotify',
        fontSizePx: 38,
        maxVisibleLines: 2,
        highlightColor: '#ffffff',
        accentColor: '#38bdf8',
        translationColor: '#e0f2fe',
        backgroundOpacity: 0,
        verticalPosition: 'bottom',
        textAlign: 'center',
        showLanguageBadge: true,
        showTranslation: true,
        fontFamily: 'Plus Jakarta Sans',
        textShadowIntensity: 85,
        displayMode: 'sentence',
        wordsPerChunk: 3,
        autoHideAfterSec: 10
      };

      let lines = [];
      let idleTimer = null;
      let wordPaceTimer = null;
      let wordStepMap = Object.create(null);

      function splitWordGroups(text, count) {
        const clean = String(text || '').trim().replace(/\s+/g, ' ');
        if (!clean) return [''];
        const size = Math.max(1, Math.min(12, count || 3));
        const words = clean.split(' ');
        if (words.length === 1 && words[0].length > size * 2 && !/[A-Za-z]/.test(words[0])) {
          const step = Math.max(2, size * 2);
          const out = [];
          for (let i = 0; i < words[0].length; i += step) {
            out.push(words[0].slice(i, i + step));
          }
          return out;
        }
        const groups = [];
        for (let i = 0; i < words.length; i += size) {
          groups.push(words.slice(i, i + size).join(' '));
        }
        return groups;
      }

      function applyStyle(style) {
        if (!style) return;
        currentStyle = Object.assign({}, currentStyle, style);
        const root = document.documentElement.style;
        root.setProperty('--mp-font', "'" + (currentStyle.fontFamily || 'Plus Jakarta Sans') + "', 'Segoe UI', sans-serif");
        root.setProperty('--mp-font-size', (currentStyle.fontSizePx || 38) + 'px');
        root.setProperty('--mp-highlight', currentStyle.highlightColor || '#ffffff');
        root.setProperty('--mp-accent', currentStyle.accentColor || '#38bdf8');
        root.setProperty('--mp-translation', currentStyle.translationColor || '#e0f2fe');
        root.setProperty('--mp-bg-opacity', String((currentStyle.backgroundOpacity || 0) / 100));
        root.setProperty('--mp-shadow-alpha', String(((currentStyle.textShadowIntensity ?? 85) / 100) * 0.92));

        stage.classList.remove('pos-top', 'pos-center', 'pos-bottom', 'align-left', 'align-center', 'align-right', 'theme-spotify', 'theme-karaoke', 'theme-minimal');
        stage.classList.add('pos-' + (currentStyle.verticalPosition || 'bottom'));
        stage.classList.add('align-' + (currentStyle.textAlign || 'center'));
        stage.classList.add('theme-' + (currentStyle.theme || 'spotify'));
        restartWordPacing();
        render();
        scheduleAutoFade();
      }

      function scheduleAutoFade() {
        if (idleTimer) clearTimeout(idleTimer);
        if (lines.length === 0) {
          stage.classList.add('idle-hidden');
          return;
        }
        stage.classList.remove('idle-hidden');
        const fadeMs = Math.max(3, Math.min(30, currentStyle.autoHideAfterSec || 10)) * 1000;
        idleTimer = setTimeout(function () {
          stage.classList.add('idle-hidden');
        }, fadeMs);
      }

      function restartWordPacing() {
        if (wordPaceTimer) {
          clearInterval(wordPaceTimer);
          wordPaceTimer = null;
        }
        if (currentStyle.displayMode !== 'words' || lines.length === 0) {
          return;
        }
        const active = lines[lines.length - 1];
        if (!active) return;
        const groups = splitWordGroups(active.originalText, currentStyle.wordsPerChunk);
        if (groups.length <= 1) {
          wordStepMap[active.id] = 0;
          return;
        }
        const curStep = wordStepMap[active.id] ?? 0;
        if (curStep >= groups.length - 1) return;
        const intervalMs = Math.max(180, Math.min(420, Math.round((active.durationMs || 1400) / groups.length)));
        wordPaceTimer = setInterval(function () {
          const next = (wordStepMap[active.id] ?? 0) + 1;
          wordStepMap[active.id] = Math.min(groups.length - 1, next);
          render();
          if (next >= groups.length - 1) {
            clearInterval(wordPaceTimer);
            wordPaceTimer = null;
          }
        }, intervalMs);
      }

      function upsertLine(entry) {
        if (!entry || !entry.id) return;
        const idx = lines.findIndex(function (l) { return l.id === entry.id; });
        if (idx >= 0) {
          lines[idx] = entry;
          if (currentStyle.displayMode === 'words') {
            const groups = splitWordGroups(entry.originalText, currentStyle.wordsPerChunk);
            wordStepMap[entry.id] = Math.max(0, groups.length - 1);
          }
        } else {
          lines.push(entry);
          wordStepMap[entry.id] = 0;
          if (lines.length > 12) lines = lines.slice(lines.length - 12);
        }
        restartWordPacing();
        render();
        scheduleAutoFade();
      }

      function render() {
        const limit = Math.max(1, Math.min(3, currentStyle.maxVisibleLines || 2));
        const visible = lines.slice(-limit);
        stack.classList.toggle('multi-line', visible.length > 1);
        stack.innerHTML = '';

        visible.forEach(function (item, idx) {
          const isActive = idx === visible.length - 1;
          const card = document.createElement('div');
          card.className = 'line-card ' + (isActive ? 'is-active' : 'is-history');

          const pill = document.createElement('div');
          pill.className = 'pill-wrap';

          const origRow = document.createElement('div');
          origRow.className = 'orig-row';

          if (currentStyle.showLanguageBadge && item.detectedLanguageLabel) {
            const badge = document.createElement('span');
            badge.className = 'lang-badge';
            badge.textContent = item.detectedLanguageLabel;
            origRow.appendChild(badge);
          }

          let displayedOrig = item.originalText || '';
          if (currentStyle.displayMode === 'words') {
            const groups = splitWordGroups(displayedOrig, currentStyle.wordsPerChunk);
            const gIdx = isActive ? Math.min(groups.length - 1, wordStepMap[item.id] ?? 0) : groups.length - 1;
            displayedOrig = groups[gIdx] || displayedOrig;
          }

          const origText = document.createElement('span');
          origText.className = 'orig-text';
          origText.style.setProperty('--sweep-ms', Math.max(900, Math.min(5000, item.durationMs || 2200)) + 'ms');
          origText.textContent = displayedOrig;
          origRow.appendChild(origText);
          pill.appendChild(origRow);

          if (currentStyle.showTranslation && item.translatedText) {
            const trText = document.createElement('div');
            trText.className = 'tr-text';
            trText.textContent = item.translatedText;
            pill.appendChild(trText);
          }

          card.appendChild(pill);
          stack.appendChild(card);
        });
      }

      function applyFullState(payload) {
        if (!payload) return;
        if (Array.isArray(payload.lines)) {
          lines = payload.lines;
        }
        if (payload.style) {
          applyStyle(payload.style);
        } else {
          render();
        }
        scheduleAutoFade();
      }

      fetch('/state')
        .then(function (r) { return r.json(); })
        .then(applyFullState)
        .catch(function () {});

      function connectSse() {
        const es = new EventSource('/events');
        es.addEventListener('state', function (e) {
          try { applyFullState(JSON.parse(e.data)); } catch (_) {}
        });
        es.addEventListener('style', function (e) {
          try {
            const data = JSON.parse(e.data);
            applyStyle(data.style);
          } catch (_) {}
        });
        es.addEventListener('line', function (e) {
          try { upsertLine(JSON.parse(e.data)); } catch (_) {}
        });
        es.addEventListener('clear', function () {
          lines = [];
          render();
          scheduleAutoFade();
        });
        es.onerror = function () {
          es.close();
          setTimeout(connectSse, 1500);
        };
      }

      connectSse();
    })();
  </script>
</body>
</html>
""";
}
