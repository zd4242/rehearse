using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using Avalonia.Threading;
using Rehearse.Models;
using Rehearse.Services.Contracts;
using Rehearse.Sync;

namespace Rehearse.Services.MobileSync;

/// <summary>
/// Lightweight, zero-dependency HTTP/1.1 + UDP LAN sync server for companion mobile devices.
/// Uses <see cref="TcpListener"/> rather than <see cref="HttpListener"/> so binding to LAN
/// interfaces works on Windows without elevated URL ACL registration.
/// </summary>
public sealed class LanSyncServer : IMobileSyncServer
{
    private const int _maxHeaderBytes = 16 * 1024;
    private const int _maxBodyBytes = 64 * 1024;
    private const int _maxFailedPinAttempts = 5;
    private static readonly TimeSpan _defaultPairingWindow = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan _beaconInterval = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan _clientTimeout = TimeSpan.FromSeconds(30);

    private readonly AppDataPaths _paths;
    private readonly ISettingsService _settingsService;
    private readonly ILoggingService _loggingService;
    private readonly int _discoveryUdpPort;
    private readonly int? _portOverride;
    private readonly object _gate = new();
    private readonly BehaviorSubject<MobileSyncServerState> _stateSubject;

    private TcpListener? _listener;
    private CancellationTokenSource? _runCts;
    private string? _activePin;
    private DateTimeOffset? _pinExpiresAtUtc;
    private int _failedPinAttempts;
    private bool _isDisposed;

    public MobileSyncServerState CurrentState => _stateSubject.Value;
    public IObservable<MobileSyncServerState> StateChanged => _stateSubject.AsObservable();

    public LanSyncServer(
        AppDataPaths paths,
        ISettingsService settingsService,
        ILoggingService loggingService,
        int discoveryUdpPort = LanSyncDefaults.DiscoveryUdpPort,
        int? portOverride = null)
    {
        _paths = paths;
        _settingsService = settingsService;
        _loggingService = loggingService;
        _discoveryUdpPort = discoveryUdpPort;
        _portOverride = portOverride;

        _stateSubject = new BehaviorSubject<MobileSyncServerState>(new MobileSyncServerState(
            IsRunning: false,
            ListeningPort: settingsService.Current.MobileSyncPort,
            LocalIpAddresses: GetLocalIpv4Addresses(),
            ActivePairingPin: null,
            PairingPinExpiresAtUtc: null,
            StatusMessage: "Sync server is off.",
            LastError: null));
    }

    public void Start(bool enablePairing = false)
    {
        lock (_gate)
        {
            if (_isDisposed)
                return;

            if (_listener != null)
            {
                if (enablePairing && !HasActivePinLocked())
                    GeneratePinLocked(_defaultPairingWindow);

                PublishStateLocked(StatusMessageForCurrentStateLocked(), lastError: null);
                return;
            }

            var requestedPort = _portOverride ?? NormalizePort(_settingsService.Current.MobileSyncPort);
            try
            {
                var listener = new TcpListener(IPAddress.Any, requestedPort);
                listener.Start();

                _listener = listener;
                _runCts = new CancellationTokenSource();

                if (enablePairing)
                    GeneratePinLocked(_defaultPairingWindow);

                var boundPort = ((IPEndPoint)listener.LocalEndpoint).Port;
                var token = _runCts.Token;

                _ = Task.Run(() => AcceptLoopAsync(listener, token), token);
                if (_discoveryUdpPort > 0)
                    _ = Task.Run(() => BeaconLoopAsync(boundPort, token), token);

                _loggingService.Information($"Mobile LAN sync server started on port {boundPort}.");
                PublishStateLocked(StatusMessageForCurrentStateLocked(), lastError: null);
            }
            catch (Exception ex)
            {
                _loggingService.Error("Failed to start Mobile LAN sync server.", ex);
                PublishStateLocked("Could not start sync server.", ex.Message);
            }
        }
    }

    public void Stop()
    {
        TcpListener? listenerToStop;
        CancellationTokenSource? ctsToCancel;

        lock (_gate)
        {
            listenerToStop = _listener;
            ctsToCancel = _runCts;
            _listener = null;
            _runCts = null;
            _activePin = null;
            _pinExpiresAtUtc = null;
            _failedPinAttempts = 0;

            PublishStateLocked("Sync server is off.", lastError: null);
        }

        try
        {
            ctsToCancel?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            listenerToStop?.Stop();
        }
        catch (SocketException)
        {
        }

        ctsToCancel?.Dispose();
        if (listenerToStop != null)
            _loggingService.Information("Mobile LAN sync server stopped.");
    }

    public string StartPairingWindow(TimeSpan? duration = null)
    {
        lock (_gate)
        {
            if (_listener == null)
                Start(enablePairing: false);

            var pin = GeneratePinLocked(duration ?? _defaultPairingWindow);
            PublishStateLocked("Waiting for phone to pair...", lastError: null);
            return pin;
        }
    }

    public void CancelPairingWindow()
    {
        lock (_gate)
        {
            _activePin = null;
            _pinExpiresAtUtc = null;
            _failedPinAttempts = 0;
            PublishStateLocked(StatusMessageForCurrentStateLocked(), lastError: null);
        }
    }

    public async Task RevokeDeviceAsync(Guid deviceId)
    {
        var removed = false;
        await UpdateSettingsAsync(settings =>
        {
            removed = settings.PairedMobileDevices.RemoveAll(d => d.Id == deviceId) > 0;
        }).ConfigureAwait(false);

        if (!removed)
            return;

        lock (_gate)
        {
            PublishStateLocked(StatusMessageForCurrentStateLocked(), lastError: null);
        }
    }

    private string GeneratePinLocked(TimeSpan duration)
    {
        _activePin = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        _pinExpiresAtUtc = DateTimeOffset.UtcNow.Add(duration);
        _failedPinAttempts = 0;
        return _activePin;
    }

    private bool HasActivePinLocked()
    {
        if (string.IsNullOrEmpty(_activePin) || _pinExpiresAtUtc is null)
            return false;

        if (DateTimeOffset.UtcNow > _pinExpiresAtUtc.Value)
        {
            _activePin = null;
            _pinExpiresAtUtc = null;
            _failedPinAttempts = 0;
            return false;
        }

        return true;
    }

    private string StatusMessageForCurrentStateLocked()
    {
        if (_listener == null)
            return "Sync server is off.";

        return HasActivePinLocked()
            ? "Ready to pair or sync on Wi-Fi."
            : "Listening for paired devices on Wi-Fi.";
    }

    private void PublishStateLocked(string statusMessage, string? lastError)
    {
        var isRunning = _listener != null;
        var port = _listener != null
            ? ((IPEndPoint)_listener.LocalEndpoint).Port
            : (_portOverride ?? NormalizePort(_settingsService.Current.MobileSyncPort));

        var hasPin = HasActivePinLocked();
        _stateSubject.OnNext(new MobileSyncServerState(
            IsRunning: isRunning,
            ListeningPort: port,
            LocalIpAddresses: GetLocalIpv4Addresses(),
            ActivePairingPin: hasPin ? _activePin : null,
            PairingPinExpiresAtUtc: hasPin ? _pinExpiresAtUtc : null,
            StatusMessage: statusMessage,
            LastError: lastError));
    }

    private void UpdateStatus(string statusMessage)
    {
        lock (_gate)
        {
            if (_listener != null)
                PublishStateLocked(statusMessage, lastError: null);
        }
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException ex)
            {
                if (!cancellationToken.IsCancellationRequested)
                    _loggingService.Warning($"Mobile sync accept error: {ex.Message}");
                break;
            }

            _ = Task.Run(() => HandleClientAsync(client, cancellationToken), cancellationToken);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken serverToken)
    {
        using (client)
        using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(serverToken))
        {
            timeoutCts.CancelAfter(_clientTimeout);
            var ct = timeoutCts.Token;

            try
            {
                await using var stream = client.GetStream();
                var request = await ReadHttpRequestAsync(stream, ct).ConfigureAwait(false);
                if (request is null)
                {
                    await WriteTextResponseAsync(stream, 400, "Bad Request", "Malformed HTTP request.", ct).ConfigureAwait(false);
                    return;
                }

                await RouteRequestAsync(request, stream, ct).ConfigureAwait(false);
                try
                {
                    client.Client.Shutdown(SocketShutdown.Send);
                }
                catch (SocketException)
                {
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
            catch (Exception ex)
            {
                _loggingService.Warning($"Mobile sync request error: {ex.Message}");
            }
        }
    }

    private async Task RouteRequestAsync(ParsedHttpRequest request, Stream responseStream, CancellationToken ct)
    {
        var path = request.Path;

        if (request.Method == "GET" && path == "/api/info")
        {
            bool isPairingActive;
            lock (_gate)
            {
                isPairingActive = HasActivePinLocked();
            }

            var info = new ServerInfoResponse(
                LanSyncDefaults.AppIdentifier,
                LanSyncDefaults.ProtocolVersion,
                EnsureServerId(),
                Environment.MachineName,
                isPairingActive);

            await WriteJsonResponseAsync(responseStream, 200, "OK", info, ct).ConfigureAwait(false);
            return;
        }

        if (request.Method == "POST" && path == "/api/pair")
        {
            await HandlePairAsync(request.Body, responseStream, ct).ConfigureAwait(false);
            return;
        }

        if (request.Method != "GET")
        {
            await WriteTextResponseAsync(responseStream, 405, "Method Not Allowed", "Method not allowed.", ct).ConfigureAwait(false);
            return;
        }

        var device = AuthenticateBearerToken(request.Headers);
        if (device is null)
        {
            await WriteTextResponseAsync(responseStream, 401, "Unauthorized", "Missing or invalid authorization token.", ct).ConfigureAwait(false);
            return;
        }

        if (path == "/api/manifest")
        {
            UpdateStatus($"Syncing with {device.DeviceName}...");
            var manifest = await SyncManifestBuilder.BuildAsync(_paths, ct).ConfigureAwait(false);
            await RecordDeviceSyncAsync(device).ConfigureAwait(false);
            await WriteJsonResponseAsync(responseStream, 200, "OK", manifest, ct).ConfigureAwait(false);
            UpdateStatus($"Last synced {device.DeviceName} at {DateTime.Now:t}.");
            return;
        }

        if (path == "/api/songs")
        {
            var songsBytes = await SyncManifestBuilder.ReadSongsSnapshotBytesAsync(_paths, ct).ConfigureAwait(false);
            await WriteBinaryResponseAsync(responseStream, 200, "OK", "application/json; charset=utf-8", songsBytes, ct).ConfigureAwait(false);
            return;
        }

        const string imagePrefix = "/api/images/";
        if (path.StartsWith(imagePrefix, StringComparison.Ordinal))
        {
            var idSegment = path[imagePrefix.Length..];
            if (!Guid.TryParseExact(idSegment, "D", out var imageId) || imageId == Guid.Empty)
            {
                await WriteTextResponseAsync(responseStream, 400, "Bad Request", "Invalid image id.", ct).ConfigureAwait(false);
                return;
            }

            var imagePath = Path.Combine(_paths.ImagesDirectory, $"{imageId:D}.png");
            if (!File.Exists(imagePath))
            {
                await WriteTextResponseAsync(responseStream, 404, "Not Found", "Image not found.", ct).ConfigureAwait(false);
                return;
            }

            await WriteFileResponseAsync(responseStream, imagePath, "image/png", ct).ConfigureAwait(false);
            return;
        }

        await WriteTextResponseAsync(responseStream, 404, "Not Found", "Endpoint not found.", ct).ConfigureAwait(false);
    }

    private async Task HandlePairAsync(byte[] body, Stream responseStream, CancellationToken ct)
    {
        PairRequest? pairRequest;
        try
        {
            pairRequest = JsonSerializer.Deserialize<PairRequest>(body, LanSyncDefaults.JsonOptions);
        }
        catch (JsonException)
        {
            await WriteTextResponseAsync(responseStream, 400, "Bad Request", "Invalid JSON body.", ct).ConfigureAwait(false);
            return;
        }

        if (pairRequest is null || string.IsNullOrWhiteSpace(pairRequest.Pin))
        {
            await WriteTextResponseAsync(responseStream, 400, "Bad Request", "PIN is required.", ct).ConfigureAwait(false);
            return;
        }

        var submittedPin = new string(pairRequest.Pin.Where(char.IsDigit).ToArray());

        bool pinMatched;
        bool wasActive;
        lock (_gate)
        {
            wasActive = HasActivePinLocked();
            if (!wasActive)
            {
                pinMatched = false;
            }
            else
            {
                var expectedBytes = Encoding.UTF8.GetBytes(_activePin!);
                var actualBytes = Encoding.UTF8.GetBytes(submittedPin);
                pinMatched = expectedBytes.Length == actualBytes.Length
                    && CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);

                if (pinMatched)
                {
                    _activePin = null;
                    _pinExpiresAtUtc = null;
                    _failedPinAttempts = 0;
                }
                else
                {
                    _failedPinAttempts++;
                    if (_failedPinAttempts >= _maxFailedPinAttempts)
                    {
                        _activePin = null;
                        _pinExpiresAtUtc = null;
                        _failedPinAttempts = 0;
                        PublishStateLocked("Pairing PIN locked after too many attempts.", lastError: null);
                    }
                }
            }
        }

        if (!wasActive)
        {
            await WriteTextResponseAsync(responseStream, 403, "Forbidden", "Pairing is not active on desktop.", ct).ConfigureAwait(false);
            return;
        }

        if (!pinMatched)
        {
            await WriteTextResponseAsync(responseStream, 401, "Unauthorized", "Incorrect pairing PIN.", ct).ConfigureAwait(false);
            return;
        }

        var tokenBytes = RandomNumberGenerator.GetBytes(32);
        var plaintextToken = Convert.ToBase64String(tokenBytes);
        var tokenHash = SyncFileHashing.ComputeSha256Hex(plaintextToken);

        var deviceName = string.IsNullOrWhiteSpace(pairRequest.DeviceName)
            ? "Android Device"
            : pairRequest.DeviceName.Trim();

        if (deviceName.Length > 64)
            deviceName = deviceName[..64];

        var pairedDevice = new PairedMobileDevice
        {
            Id = Guid.NewGuid(),
            DeviceName = deviceName,
            TokenHash = tokenHash,
            PairedAtUtc = DateTimeOffset.UtcNow
        };

        var serverId = await EnsureServerIdAsync().ConfigureAwait(false);
        await UpdateSettingsAsync(settings => settings.PairedMobileDevices.Add(pairedDevice)).ConfigureAwait(false);

        lock (_gate)
        {
            PublishStateLocked($"Paired with {deviceName}.", lastError: null);
        }

        var response = new PairResponse(pairedDevice.Id, plaintextToken, serverId, Environment.MachineName);
        await WriteJsonResponseAsync(responseStream, 200, "OK", response, ct).ConfigureAwait(false);
    }

    private PairedMobileDevice? AuthenticateBearerToken(Dictionary<string, string> headers)
    {
        if (!headers.TryGetValue("authorization", out var authHeader))
            return null;

        const string prefix = "Bearer ";
        if (!authHeader.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return null;

        var rawToken = authHeader[prefix.Length..].Trim();
        if (string.IsNullOrEmpty(rawToken))
            return null;

        var incomingHashBytes = Encoding.ASCII.GetBytes(SyncFileHashing.ComputeSha256Hex(rawToken));
        foreach (var device in _settingsService.Current.PairedMobileDevices.ToList())
        {
            if (string.IsNullOrEmpty(device.TokenHash))
                continue;

            var storedBytes = Encoding.ASCII.GetBytes(device.TokenHash);
            if (storedBytes.Length == incomingHashBytes.Length
                && CryptographicOperations.FixedTimeEquals(storedBytes, incomingHashBytes))
            {
                return device;
            }
        }

        return null;
    }

    private async Task RecordDeviceSyncAsync(PairedMobileDevice device)
    {
        try
        {
            await UpdateSettingsAsync(settings =>
            {
                var target = settings.PairedMobileDevices.FirstOrDefault(d => d.Id == device.Id);
                if (target != null)
                    target.LastSyncedAtUtc = DateTimeOffset.UtcNow;
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _loggingService.Warning($"Failed to persist device last-sync timestamp: {ex.Message}");
        }
    }

    private async Task<Guid> EnsureServerIdAsync()
    {
        if (_settingsService.Current.MobileSyncServerId == Guid.Empty)
        {
            var newId = Guid.NewGuid();
            await UpdateSettingsAsync(settings => settings.MobileSyncServerId = newId).ConfigureAwait(false);
        }

        return _settingsService.Current.MobileSyncServerId;
    }

    private Guid EnsureServerId()
    {
        if (_settingsService.Current.MobileSyncServerId == Guid.Empty)
        {
            var newId = Guid.NewGuid();
            UpdateSettingsAsync(settings => settings.MobileSyncServerId = newId).GetAwaiter().GetResult();
        }

        return _settingsService.Current.MobileSyncServerId;
    }

    /// <summary>
    /// Runs settings mutations on the Avalonia UI thread when a dispatcher is running so UI-bound
    /// <see cref="ISettingsService.SettingsChanged"/> subscribers never throw cross-thread errors.
    /// </summary>
    private async Task UpdateSettingsAsync(Action<AppSettings> mutate)
    {
        if (Application.Current != null && !Dispatcher.UIThread.CheckAccess())
        {
            await Dispatcher.UIThread.InvokeAsync(() => _settingsService.Update(mutate));
            return;
        }

        _settingsService.Update(mutate);
    }

    private async Task BeaconLoopAsync(int httpPort, CancellationToken cancellationToken)
    {
        using var udpClient = new UdpClient { EnableBroadcast = true };
        var serverId = EnsureServerId();
        var payload = JsonSerializer.SerializeToUtf8Bytes(
            new LanDiscoveryBeacon(
                LanSyncDefaults.AppIdentifier,
                LanSyncDefaults.ProtocolVersion,
                serverId,
                Environment.MachineName,
                httpPort),
            LanSyncDefaults.JsonOptions);

        while (!cancellationToken.IsCancellationRequested)
        {
            foreach (var broadcastAddress in GetBroadcastAddresses())
            {
                try
                {
                    await udpClient.SendAsync(payload, payload.Length, new IPEndPoint(broadcastAddress, _discoveryUdpPort))
                        .ConfigureAwait(false);
                }
                catch (SocketException)
                {
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
            }

            try
            {
                await Task.Delay(_beaconInterval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private static async Task<ParsedHttpRequest?> ReadHttpRequestAsync(Stream stream, CancellationToken ct)
    {
        var headerBuffer = new MemoryStream();
        var oneByte = new byte[1];
        var matchState = 0;

        while (headerBuffer.Length < _maxHeaderBytes)
        {
            var read = await stream.ReadAsync(oneByte.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (read == 0)
                return null;

            var b = oneByte[0];
            headerBuffer.WriteByte(b);

            matchState = (matchState, b) switch
            {
                (0, (byte)'\r') => 1,
                (1, (byte)'\n') => 2,
                (2, (byte)'\r') => 3,
                (3, (byte)'\n') => 4,
                (_, (byte)'\r') => 1,
                _ => 0
            };

            if (matchState == 4)
                break;
        }

        if (matchState != 4)
            return null;

        var headerText = Encoding.ASCII.GetString(headerBuffer.GetBuffer(), 0, (int)headerBuffer.Length);
        var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
            return null;

        var requestLineParts = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (requestLineParts.Length < 2)
            return null;

        var method = requestLineParts[0].ToUpperInvariant();
        var rawTarget = requestLineParts[1];
        var queryIndex = rawTarget.IndexOf('?');
        var path = queryIndex >= 0 ? rawTarget[..queryIndex] : rawTarget;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(':');
            if (colon <= 0)
                continue;

            var name = lines[i][..colon].Trim();
            var value = lines[i][(colon + 1)..].Trim();
            headers[name] = value;
        }

        var body = Array.Empty<byte>();
        if (headers.TryGetValue("transfer-encoding", out var transferEncoding)
            && transferEncoding.Contains("chunked", StringComparison.OrdinalIgnoreCase))
        {
            var chunkedBody = await ReadChunkedBodyAsync(stream, ct).ConfigureAwait(false);
            if (chunkedBody is null)
                return null;
            body = chunkedBody;
        }
        else if (headers.TryGetValue("content-length", out var lenText)
            && int.TryParse(lenText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var contentLength))
        {
            if (contentLength is < 0 or > _maxBodyBytes)
                return null;

            if (contentLength > 0)
            {
                body = new byte[contentLength];
                if (!await ReadExactAsync(stream, body, ct).ConfigureAwait(false))
                    return null;
            }
        }

        return new ParsedHttpRequest(method, path, headers, body);
    }

    private static async Task<byte[]?> ReadChunkedBodyAsync(Stream stream, CancellationToken ct)
    {
        using var output = new MemoryStream();
        while (true)
        {
            var sizeLine = await ReadCrLfLineAsync(stream, 64, ct).ConfigureAwait(false);
            if (sizeLine is null)
                return null;

            var semi = sizeLine.IndexOf(';');
            var hexPart = (semi >= 0 ? sizeLine[..semi] : sizeLine).Trim();
            if (!int.TryParse(hexPart, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var chunkSize)
                || chunkSize < 0)
            {
                return null;
            }

            if (chunkSize == 0)
            {
                // Consume trailing headers up to the final empty CRLF line.
                while (true)
                {
                    var trailer = await ReadCrLfLineAsync(stream, 1024, ct).ConfigureAwait(false);
                    if (trailer is null || trailer.Length == 0)
                        break;
                }
                return output.ToArray();
            }

            if (output.Length + chunkSize > _maxBodyBytes)
                return null;

            var chunk = new byte[chunkSize];
            if (!await ReadExactAsync(stream, chunk, ct).ConfigureAwait(false))
                return null;

            output.Write(chunk, 0, chunk.Length);

            var trailingCrLf = new byte[2];
            if (!await ReadExactAsync(stream, trailingCrLf, ct).ConfigureAwait(false)
                || trailingCrLf[0] != (byte)'\r'
                || trailingCrLf[1] != (byte)'\n')
            {
                return null;
            }
        }
    }

    private static async Task<string?> ReadCrLfLineAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        var buffer = new List<byte>(32);
        var oneByte = new byte[1];
        while (buffer.Count < maxBytes)
        {
            var n = await stream.ReadAsync(oneByte.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (n == 0)
                return null;

            buffer.Add(oneByte[0]);
            if (buffer.Count >= 2 && buffer[^2] == (byte)'\r' && buffer[^1] == (byte)'\n')
                return Encoding.ASCII.GetString(buffer.ToArray(), 0, buffer.Count - 2);
        }

        return null;
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var totalRead = 0;
        while (totalRead < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), ct).ConfigureAwait(false);
            if (n == 0)
                return false;
            totalRead += n;
        }

        return true;
    }

    private static Task WriteJsonResponseAsync<T>(Stream stream, int statusCode, string reason, T value, CancellationToken ct)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(value, LanSyncDefaults.JsonOptions);
        return WriteBinaryResponseAsync(stream, statusCode, reason, "application/json; charset=utf-8", payload, ct);
    }

    private static Task WriteTextResponseAsync(Stream stream, int statusCode, string reason, string body, CancellationToken ct)
    {
        var payload = Encoding.UTF8.GetBytes(body);
        return WriteBinaryResponseAsync(stream, statusCode, reason, "text/plain; charset=utf-8", payload, ct);
    }

    private static async Task WriteBinaryResponseAsync(
        Stream stream,
        int statusCode,
        string reason,
        string contentType,
        byte[] payload,
        CancellationToken ct)
    {
        var header = $"HTTP/1.1 {statusCode} {reason}\r\n"
            + $"Content-Type: {contentType}\r\n"
            + $"Content-Length: {payload.Length}\r\n"
            + "Connection: close\r\n\r\n";

        var headerBytes = Encoding.ASCII.GetBytes(header);
        await stream.WriteAsync(headerBytes, ct).ConfigureAwait(false);
        if (payload.Length > 0)
            await stream.WriteAsync(payload, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task WriteFileResponseAsync(
        Stream responseStream,
        string filePath,
        string contentType,
        CancellationToken ct)
    {
        await using var fileStream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            bufferSize: 65536,
            useAsync: true);

        var header = $"HTTP/1.1 200 OK\r\n"
            + $"Content-Type: {contentType}\r\n"
            + $"Content-Length: {fileStream.Length}\r\n"
            + "Connection: close\r\n\r\n";

        var headerBytes = Encoding.ASCII.GetBytes(header);
        await responseStream.WriteAsync(headerBytes, ct).ConfigureAwait(false);
        await fileStream.CopyToAsync(responseStream, ct).ConfigureAwait(false);
        await responseStream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static int NormalizePort(int port) =>
        port is >= 1024 and <= 65535 ? port : LanSyncDefaults.DefaultHttpPort;

    public static IReadOnlyList<string> GetLocalIpv4Addresses()
    {
        var addresses = new List<string>();
        try
        {
            foreach (var iface in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (iface.OperationalStatus != OperationalStatus.Up)
                    continue;

                if (iface.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;

                foreach (var unicast in iface.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                        continue;

                    var bytes = unicast.Address.GetAddressBytes();
                    // Exclude link-local APIPA addresses (169.254.x.x)
                    if (bytes[0] == 169 && bytes[1] == 254)
                        continue;

                    addresses.Add(unicast.Address.ToString());
                }
            }
        }
        catch (NetworkInformationException)
        {
        }

        return addresses.Distinct().ToList();
    }

    private static IReadOnlyList<IPAddress> GetBroadcastAddresses()
    {
        var results = new HashSet<IPAddress> { IPAddress.Broadcast };
        try
        {
            foreach (var iface in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (iface.OperationalStatus != OperationalStatus.Up)
                    continue;

                if (iface.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;

                foreach (var unicast in iface.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || unicast.IPv4Mask is null)
                        continue;

                    var ipBytes = unicast.Address.GetAddressBytes();
                    if (ipBytes[0] == 169 && ipBytes[1] == 254)
                        continue;

                    var maskBytes = unicast.IPv4Mask.GetAddressBytes();
                    var broadcastBytes = new byte[4];
                    for (var i = 0; i < 4; i++)
                        broadcastBytes[i] = (byte)(ipBytes[i] | ~maskBytes[i]);

                    results.Add(new IPAddress(broadcastBytes));
                }
            }
        }
        catch (NetworkInformationException)
        {
        }

        return results.ToList();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_isDisposed)
                return;
            _isDisposed = true;
        }

        Stop();
        _stateSubject.Dispose();
    }

    private sealed record ParsedHttpRequest(
        string Method,
        string Path,
        Dictionary<string, string> Headers,
        byte[] Body);
}
