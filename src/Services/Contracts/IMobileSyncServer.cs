namespace Rehearse.Services.Contracts;

public sealed record MobileSyncServerState(
    bool IsRunning,
    int ListeningPort,
    IReadOnlyList<string> LocalIpAddresses,
    string? ActivePairingPin,
    DateTimeOffset? PairingPinExpiresAtUtc,
    string StatusMessage,
    string? LastError);

public interface IMobileSyncServer : IDisposable
{
    MobileSyncServerState CurrentState { get; }
    IObservable<MobileSyncServerState> StateChanged { get; }

    void Start(bool enablePairing = false);
    void Stop();
    string StartPairingWindow(TimeSpan? duration = null);
    void CancelPairingWindow();
    Task RevokeDeviceAsync(Guid deviceId);
}
