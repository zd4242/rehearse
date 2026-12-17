using System.Text.Json;

namespace Rehearse.Sync;

public static class LanSyncDefaults
{
    public const int ProtocolVersion = 1;
    public const int ManifestSchemaVersion = 1;
    public const int DefaultHttpPort = 47832;
    public const int DiscoveryUdpPort = 47831;
    public const string AppIdentifier = "Rehearse";

    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
}

public sealed record SyncAssetEntry(Guid Id, long SizeBytes);

public sealed record SyncManifest(
    int SchemaVersion,
    DateTimeOffset GeneratedAtUtc,
    string SongsSha256,
    int SongCount,
    List<SyncAssetEntry> Images,
    List<SyncAssetEntry> Videos);

public sealed record LanDiscoveryBeacon(
    string App,
    int ProtocolVersion,
    Guid ServerId,
    string HostName,
    int HttpPort);

public sealed record ServerInfoResponse(
    string App,
    int ProtocolVersion,
    Guid ServerId,
    string HostName,
    bool IsPairingActive);

public sealed record PairRequest(string Pin, string DeviceName);

public sealed record PairResponse(
    Guid DeviceId,
    string Token,
    Guid ServerId,
    string HostName);

public sealed record SyncProgress(string StatusText, int CompletedSteps, int TotalSteps)
{
    public double Fraction => TotalSteps > 0
        ? Math.Clamp((double)CompletedSteps / TotalSteps, 0, 1)
        : 0;
}

public sealed record SyncResult(
    bool SongsUpdated,
    int SongCount,
    int ImagesDownloaded,
    int ImagesDeleted,
    DateTimeOffset CompletedAtUtc);

public sealed class SyncUnauthorizedException : Exception
{
    public SyncUnauthorizedException(string message = "This device is no longer paired with the desktop server.")
        : base(message)
    {
    }
}
