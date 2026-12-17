using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace Rehearse.Sync;

public sealed record DiscoveredLanServer(
    Guid ServerId,
    string HostName,
    string IpAddress,
    int HttpPort,
    DateTimeOffset LastSeenUtc)
{
    public string BaseUrl => $"http://{IpAddress}:{HttpPort}";
}

/// <summary>
/// Listens on the LAN UDP discovery port for active Desktop Rehearse sync servers.
/// </summary>
public sealed class LanDiscoveryListener : IDisposable
{
    private readonly int _udpPort;
    private UdpClient? _udpClient;

    public LanDiscoveryListener(int udpPort = LanSyncDefaults.DiscoveryUdpPort)
    {
        _udpPort = udpPort;
    }

    public async Task ListenAsync(
        Action<DiscoveredLanServer> onDiscovered,
        CancellationToken cancellationToken)
    {
        _udpClient?.Dispose();
        _udpClient = new UdpClient();
        _udpClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _udpClient.Client.Bind(new IPEndPoint(IPAddress.Any, _udpPort));
        _udpClient.EnableBroadcast = true;

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var result = await _udpClient.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                var beacon = TryParseBeacon(result.Buffer);
                if (beacon is null)
                    continue;

                var discovered = new DiscoveredLanServer(
                    beacon.ServerId,
                    beacon.HostName,
                    result.RemoteEndPoint.Address.MapToIPv4().ToString(),
                    beacon.HttpPort,
                    DateTimeOffset.UtcNow);

                onDiscovered(discovered);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public static LanDiscoveryBeacon? TryParseBeacon(ReadOnlySpan<byte> payload)
    {
        try
        {
            var beacon = JsonSerializer.Deserialize<LanDiscoveryBeacon>(payload, LanSyncDefaults.JsonOptions);
            if (beacon is null
                || !string.Equals(beacon.App, LanSyncDefaults.AppIdentifier, StringComparison.Ordinal)
                || beacon.ProtocolVersion != LanSyncDefaults.ProtocolVersion
                || beacon.ServerId == Guid.Empty
                || beacon.HttpPort is <= 0 or > 65535
                || string.IsNullOrWhiteSpace(beacon.HostName))
            {
                return null;
            }

            return beacon;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _udpClient?.Dispose();
        _udpClient = null;
    }
}
