using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using MyPartner.Core.Bridge;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;

namespace MyPartner.Host.Services;

/// <summary>
/// Ephemeral, zero-cloud local Wi-Fi (RFC1918 LAN) file-drop HTTP server using <see cref="TcpListener"/>
/// (no Administrator URLACL required) with 256-bit constant-time token validation, symlink rejection,
/// peer IP allowlisting, bounded concurrency, 5-minute TTL auto-expiry, and max-download revocation.
/// </summary>
internal sealed class LocalFileDropService : ILocalFileDropService, IDisposable
{
    public const long MaxShareFileSizeBytes = 2L * 1024 * 1024 * 1024; // 2 GB
    public const int DefaultMaxDownloads = 3;
    public const int MaxConcurrentClients = 4;
    public const int MaxHeaderBytes = 4096;
    private const int StreamBufferSize = 65536;
    private static readonly TimeSpan HeaderReadTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(5);

    private readonly IPAddress? _bindAddressOverride;
    private readonly TimeSpan _ttl;
    private readonly int _maxDownloads;
    private readonly Action<LanShareStatus>? _onStatusChanged;
    private readonly object _lock = new();

    private ActiveShareSession? _activeSession;
    private bool _disposed;

    public LocalFileDropService(Action<LanShareStatus>? onStatusChanged = null)
        : this(bindAddressOverride: null, ttl: DefaultTtl, maxDownloads: DefaultMaxDownloads, onStatusChanged)
    {
    }

    internal LocalFileDropService(
        IPAddress? bindAddressOverride,
        TimeSpan ttl,
        int maxDownloads,
        Action<LanShareStatus>? onStatusChanged = null)
    {
        _bindAddressOverride = bindAddressOverride;
        _ttl = ttl > TimeSpan.Zero ? ttl : DefaultTtl;
        _maxDownloads = Math.Clamp(maxDownloads, 1, 20);
        _onStatusChanged = onStatusChanged;
    }

    public LanShareStatus GetStatus()
    {
        lock (_lock)
        {
            if (_disposed || _activeSession is null || _activeSession.IsExpired)
            {
                return LanShareStatus.Inactive;
            }

            return _activeSession.BuildStatusSnapshot();
        }
    }

    public Task<LanShareStatus> StartShareAsync(FileShelfItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Task.Run(() => StartShareCore(item, cancellationToken), cancellationToken);
    }

    private LanShareStatus StartShareCore(FileShelfItem item, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        PathValidationResult validation = FilePathValidator.ValidateLocalPath(item.FilePath);
        if (!validation.IsValid)
        {
            throw new ArgumentException(validation.RejectionReason ?? "Invalid local file path.", nameof(item));
        }

        string canonicalPath = validation.CanonicalPath;
        if (!File.Exists(canonicalPath))
        {
            throw new FileNotFoundException("The selected file no longer exists on disk.", canonicalPath);
        }

        var fileInfo = new FileInfo(canonicalPath);
        if ((fileInfo.Attributes & FileAttributes.Directory) != 0)
        {
            throw new ArgumentException("Folders cannot be shared directly via Send to Phone.", nameof(item));
        }

        if (IsSymbolicLinkOrJunction(canonicalPath))
        {
            throw new ArgumentException("Symbolic links and junctions are blocked for security.", nameof(item));
        }

        if (fileInfo.Length > MaxShareFileSizeBytes)
        {
            throw new ArgumentException("File exceeds the 2 GB local share limit.", nameof(item));
        }

        IPAddress bindIp = _bindAddressOverride ?? DetectActiveLanIpv4()
            ?? throw new InvalidOperationException("No active private Wi-Fi/LAN IPv4 network found. Connect to a local network first.");

        if (!LanDropSecurity.IsPrivateLanIpv4(bindIp))
        {
            throw new InvalidOperationException("Refusing to bind local file share to a non-private IP address.");
        }

        ActiveShareSession? previous;
        ActiveShareSession created;
        LanShareStatus statusSnapshot;

        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            previous = _activeSession;
            _activeSession = null;

            string token = LanDropSecurity.GenerateShareToken();
            var listener = new TcpListener(bindIp, 0);
            listener.Start(backlog: 8);
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            string ipText = bindIp.ToString();
            string url = $"http://{ipText}:{port}/d/{token}";
            QrMatrixResult qr = LocalQrCodeGenerator.Generate(url);
            DateTimeOffset expiresAtUtc = DateTimeOffset.UtcNow.Add(_ttl);

            created = new ActiveShareSession(
                shareId: token[..8],
                token: token,
                canonicalPath: canonicalPath,
                fileName: fileInfo.Name,
                fileSize: fileInfo.Length,
                lanIp: ipText,
                port: port,
                url: url,
                expiresAtUtc: expiresAtUtc,
                maxDownloads: _maxDownloads,
                qr: qr,
                listener: listener,
                ttl: _ttl,
                onAutoStop: HandleSessionAutoStopped);

            _activeSession = created;
            statusSnapshot = created.BuildStatusSnapshot();
        }

        previous?.Dispose();
        created.StartAcceptLoop();
        NotifyStatusChanged(statusSnapshot);
        return statusSnapshot;
    }

    public Task<LanShareStatus> StopShareAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            ActiveShareSession? session;
            lock (_lock)
            {
                session = _activeSession;
                _activeSession = null;
            }

            session?.Dispose();
            NotifyStatusChanged(LanShareStatus.Inactive);
            return LanShareStatus.Inactive;
        }, cancellationToken);
    }

    private void HandleSessionAutoStopped(ActiveShareSession session)
    {
        bool cleared = false;
        lock (_lock)
        {
            if (ReferenceEquals(_activeSession, session))
            {
                _activeSession = null;
                cleared = true;
            }
        }

        session.Dispose();
        if (cleared)
        {
            NotifyStatusChanged(LanShareStatus.Inactive);
        }
    }

    private void NotifyStatusChanged(LanShareStatus status)
    {
        try
        {
            _onStatusChanged?.Invoke(status);
        }
        catch
        {
            // Status observers must not break server lifecycle.
        }
    }

    internal static bool IsSymbolicLinkOrJunction(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if ((info.Attributes & FileAttributes.ReparsePoint) == 0)
            {
                return false;
            }

            // On Windows 10/11, OneDrive Files On-Demand sets ReparsePoint (IO_REPARSE_TAG_CLOUD) on
            // normal user files. Only block real symbolic links / junctions that resolve to a link target.
            if (!string.IsNullOrEmpty(info.LinkTarget))
            {
                return true;
            }

            return File.ResolveLinkTarget(path, returnFinalTarget: false) is not null;
        }
        catch
        {
            return false;
        }
    }

    internal static IPAddress? DetectActiveLanIpv4()
    {
        IPAddress? preferredWifi = null;
        IPAddress? preferredEthernet = null;
        IPAddress? fallback = null;

        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                string desc = $"{nic.Name} {nic.Description}".ToLowerInvariant();
                bool isVirtual = desc.Contains("hyper-v") ||
                                 desc.Contains("wsl") ||
                                 desc.Contains("vethernet") ||
                                 desc.Contains("virtualbox") ||
                                 desc.Contains("vmware") ||
                                 desc.Contains("docker") ||
                                 desc.Contains("tailscale") ||
                                 desc.Contains("zerotier") ||
                                 desc.Contains("vpn");

                IPInterfaceProperties props = nic.GetIPProperties();
                bool hasGateway = props.GatewayAddresses.Any(g =>
                    g.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !g.Address.Equals(IPAddress.Any));

                foreach (UnicastIPAddressInformation uni in props.UnicastAddresses)
                {
                    IPAddress ip = uni.Address;
                    if (ip.AddressFamily != AddressFamily.InterNetwork)
                    {
                        continue;
                    }

                    if (!LanDropSecurity.IsPrivateLanIpv4(ip) || IPAddress.IsLoopback(ip))
                    {
                        continue;
                    }

                    if (!isVirtual && hasGateway)
                    {
                        if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 && preferredWifi is null)
                        {
                            preferredWifi = ip;
                            break;
                        }

                        if (nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet && preferredEthernet is null)
                        {
                            preferredEthernet = ip;
                            break;
                        }
                    }

                    if (!isVirtual && fallback is null)
                    {
                        fallback = ip;
                    }
                }
            }
        }
        catch
        {
            // Ignore interface enumeration failures gracefully.
        }

        // Prefer Wi-Fi so phones on the same wireless LAN connect reliably even with router wired/wireless isolation.
        return preferredWifi ?? preferredEthernet ?? fallback;
    }

    public void Dispose()
    {
        ActiveShareSession? session;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            session = _activeSession;
            _activeSession = null;
        }

        session?.Dispose();
    }

    private sealed class ActiveShareSession : IDisposable
    {
        private readonly string _shareId;
        private readonly string _token;
        private readonly string _canonicalPath;
        private readonly string _fileName;
        private readonly long _fileSize;
        private readonly string _lanIp;
        private readonly int _port;
        private readonly string _url;
        private readonly DateTimeOffset _expiresAtUtc;
        private readonly int _maxDownloads;
        private readonly QrMatrixResult _qr;
        private readonly TcpListener _listener;
        private readonly Action<ActiveShareSession> _onAutoStop;
        private readonly CancellationTokenSource _cts = new();
        private readonly SemaphoreSlim _clientSlots = new(MaxConcurrentClients, MaxConcurrentClients);
        private readonly Timer _expiryTimer;

        private int _downloadsUsed;
        private int _disposedFlag;

        public ActiveShareSession(
            string shareId,
            string token,
            string canonicalPath,
            string fileName,
            long fileSize,
            string lanIp,
            int port,
            string url,
            DateTimeOffset expiresAtUtc,
            int maxDownloads,
            QrMatrixResult qr,
            TcpListener listener,
            TimeSpan ttl,
            Action<ActiveShareSession> onAutoStop)
        {
            _shareId = shareId;
            _token = token;
            _canonicalPath = canonicalPath;
            _fileName = fileName;
            _fileSize = fileSize;
            _lanIp = lanIp;
            _port = port;
            _url = url;
            _expiresAtUtc = expiresAtUtc;
            _maxDownloads = maxDownloads;
            _qr = qr;
            _listener = listener;
            _onAutoStop = onAutoStop;
            _expiryTimer = new Timer(_ => _onAutoStop(this), null, ttl, Timeout.InfiniteTimeSpan);
        }

        public bool IsExpired => DateTimeOffset.UtcNow >= _expiresAtUtc || Volatile.Read(ref _disposedFlag) != 0;

        public LanShareStatus BuildStatusSnapshot() => new(
            Active: true,
            ShareId: _shareId,
            FileName: _fileName,
            FileSize: _fileSize,
            Url: _url,
            LanIp: _lanIp,
            Port: _port,
            ExpiresAtUtc: _expiresAtUtc,
            MaxDownloads: _maxDownloads,
            DownloadsUsed: Math.Min(Volatile.Read(ref _downloadsUsed), _maxDownloads),
            QrSize: _qr.Size,
            QrModules: _qr.Modules);

        public void StartAcceptLoop()
        {
            _ = Task.Run(AcceptLoopAsync);
        }

        private async Task AcceptLoopAsync()
        {
            CancellationToken ct = _cts.Token;
            while (!ct.IsCancellationRequested)
            {
                TcpClient? client = null;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    if (ct.IsCancellationRequested)
                    {
                        break;
                    }

                    continue;
                }

                if (!_clientSlots.Wait(0))
                {
                    client.Dispose();
                    continue;
                }

                TcpClient accepted = client;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await HandleClientAsync(accepted, ct).ConfigureAwait(false);
                    }
                    finally
                    {
                        accepted.Dispose();
                        try
                        {
                            _clientSlots.Release();
                        }
                        catch (ObjectDisposedException)
                        {
                        }
                    }
                });
            }
        }

        private async Task HandleClientAsync(TcpClient client, CancellationToken sessionCt)
        {
            // Enforce private RFC1918 LAN / loopback peer IP.
            if (client.Client.RemoteEndPoint is not IPEndPoint remoteEp ||
                !LanDropSecurity.IsPrivateLanIpv4(remoteEp.Address))
            {
                return;
            }

            client.NoDelay = true;
            using var headerCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCt);
            headerCts.CancelAfter(HeaderReadTimeout);

            NetworkStream netStream = client.GetStream();
            string? requestLine;
            try
            {
                requestLine = await ReadRequestLineAsync(netStream, headerCts.Token).ConfigureAwait(false);
            }
            catch
            {
                return;
            }

            if (!LanDropSecurity.TryParseHttpRequestLine(requestLine, out string method, out string path))
            {
                await WriteSimpleResponseAsync(netStream, "400 Bad Request", "Bad Request", sessionCt).ConfigureAwait(false);
                return;
            }

            if (method is not ("GET" or "HEAD"))
            {
                await WriteSimpleResponseAsync(netStream, "405 Method Not Allowed", "Method Not Allowed", sessionCt).ConfigureAwait(false);
                return;
            }

            if (IsExpired || !LanDropSecurity.ValidateConstantTimePathToken(_token, path))
            {
                await WriteSimpleResponseAsync(netStream, "404 Not Found", "Not Found", sessionCt).ConfigureAwait(false);
                return;
            }

            bool isGet = string.Equals(method, "GET", StringComparison.Ordinal);
            if (isGet)
            {
                int slot = Interlocked.Increment(ref _downloadsUsed);
                if (slot > _maxDownloads)
                {
                    await WriteSimpleResponseAsync(netStream, "404 Not Found", "Share Limit Reached", sessionCt).ConfigureAwait(false);
                    _onAutoStop(this);
                    return;
                }
            }

            FileStream? fs = null;
            try
            {
                if (!File.Exists(_canonicalPath) || IsSymbolicLinkOrJunction(_canonicalPath))
                {
                    await WriteSimpleResponseAsync(netStream, "404 Not Found", "File Unavailable", sessionCt).ConfigureAwait(false);
                    _onAutoStop(this);
                    return;
                }

                fs = new FileStream(
                    _canonicalPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read | FileShare.Delete,
                    StreamBufferSize,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);

                long length = fs.Length;
                (string asciiFallback, string rfc5987) = LanDropSecurity.SanitizeDownloadFileName(_fileName);
                string headers =
                    "HTTP/1.1 200 OK\r\n" +
                    "Content-Type: application/octet-stream\r\n" +
                    $"Content-Length: {length.ToString(CultureInfo.InvariantCulture)}\r\n" +
                    $"Content-Disposition: attachment; filename=\"{asciiFallback}\"; filename*=UTF-8''{rfc5987}\r\n" +
                    "X-Content-Type-Options: nosniff\r\n" +
                    "Cache-Control: no-store, no-cache, must-revalidate\r\n" +
                    "Content-Security-Policy: default-src 'none'\r\n" +
                    "Connection: close\r\n\r\n";

                byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
                await netStream.WriteAsync(headerBytes, sessionCt).ConfigureAwait(false);

                if (isGet)
                {
                    byte[] buffer = new byte[StreamBufferSize];
                    while (true)
                    {
                        int read = await fs.ReadAsync(buffer, sessionCt).ConfigureAwait(false);
                        if (read <= 0)
                        {
                            break;
                        }

                        await netStream.WriteAsync(buffer.AsMemory(0, read), sessionCt).ConfigureAwait(false);
                    }
                }

                await netStream.FlushAsync(sessionCt).ConfigureAwait(false);
            }
            catch
            {
                // Client disconnected or session was cancelled; exit quietly.
            }
            finally
            {
                if (fs is not null)
                {
                    await fs.DisposeAsync().ConfigureAwait(false);
                }
            }

            if (isGet && Volatile.Read(ref _downloadsUsed) >= _maxDownloads)
            {
                _onAutoStop(this);
            }
        }

        private static async Task<string?> ReadRequestLineAsync(NetworkStream stream, CancellationToken ct)
        {
            byte[] buf = new byte[MaxHeaderBytes];
            int total = 0;

            while (total < buf.Length)
            {
                int read = await stream.ReadAsync(buf.AsMemory(total, buf.Length - total), ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                total += read;
                string text = Encoding.ASCII.GetString(buf, 0, total);
                int headerEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                int lineEnd = text.IndexOf("\r\n", StringComparison.Ordinal);
                if (headerEnd >= 0 && lineEnd >= 0)
                {
                    return text[..lineEnd];
                }
            }

            return null;
        }

        private static async Task WriteSimpleResponseAsync(
            NetworkStream stream,
            string status,
            string body,
            CancellationToken ct)
        {
            byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
            string response =
                $"HTTP/1.1 {status}\r\n" +
                "Content-Type: text/plain; charset=utf-8\r\n" +
                $"Content-Length: {bodyBytes.Length.ToString(CultureInfo.InvariantCulture)}\r\n" +
                "X-Content-Type-Options: nosniff\r\n" +
                "Cache-Control: no-store\r\n" +
                "Content-Security-Policy: default-src 'none'\r\n" +
                "Connection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(response);
            try
            {
                await stream.WriteAsync(headerBytes, ct).ConfigureAwait(false);
                await stream.WriteAsync(bodyBytes, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                // Ignore closed client sockets.
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposedFlag, 1) != 0)
            {
                return;
            }

            try { _expiryTimer.Dispose(); } catch { }
            try { _cts.Cancel(); } catch { }
            try { _listener.Stop(); } catch { }
            try { _cts.Dispose(); } catch { }
            try { _clientSlots.Dispose(); } catch { }
        }
    }
}
