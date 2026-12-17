using System.Net;
using System.Net.Http;
using System.Text.Json;
using Rehearse.Models;
using Rehearse.Models.Media;
using Rehearse.Services;
using Rehearse.Services.MobileSync;
using Rehearse.Sync;
using Rehearse.Tests.Fakes;

namespace Rehearse.Tests.Sync;

public class LanSyncServerTests : IDisposable
{
    private readonly string _desktopRoot;
    private readonly string _mobileRoot;
    private readonly AppDataPaths _desktopPaths;
    private readonly AppDataPaths _mobilePaths;

    public LanSyncServerTests()
    {
        _desktopRoot = Path.Combine(Path.GetTempPath(), $"rehearse-lan-desk-{Guid.NewGuid():N}");
        _mobileRoot = Path.Combine(Path.GetTempPath(), $"rehearse-lan-mob-{Guid.NewGuid():N}");
        _desktopPaths = new AppDataPaths(_desktopRoot);
        _mobilePaths = new AppDataPaths(_mobileRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_desktopRoot))
            Directory.Delete(_desktopRoot, recursive: true);

        if (Directory.Exists(_mobileRoot))
            Directory.Delete(_mobileRoot, recursive: true);
    }

    [Fact]
    public async Task PairAuthenticateSyncAndRevokeEndToEnd()
    {
        Directory.CreateDirectory(_desktopPaths.ImagesDirectory);
        var imageId = Guid.NewGuid();
        var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4 };
        await File.WriteAllBytesAsync(Path.Combine(_desktopPaths.ImagesDirectory, $"{imageId:D}.png"), pngBytes);

        var song = new Song
        {
            Title = "Neon",
            Artist = "John Mayer",
            Notes = "Drop C tuning",
            Media = [new TablatureMedia { Title = "Main Tab", ImageIds = [imageId] }]
        };
        var songsBytes = JsonSerializer.SerializeToUtf8Bytes(new SongData { Songs = [song] }, SongDataReader.JsonOptions);
        await File.WriteAllBytesAsync(_desktopPaths.SongsFilePath, songsBytes);

        var settingsService = new FakeSettingsService();
        using var server = new LanSyncServer(
            _desktopPaths,
            settingsService,
            new FakeLoggingService(),
            discoveryUdpPort: 0,
            portOverride: 0);

        server.Start(enablePairing: true);
        var state = server.CurrentState;
        Assert.True(state.IsRunning);
        Assert.True(state.ListeningPort > 0);
        Assert.NotNull(state.ActivePairingPin);

        var baseUrl = $"http://127.0.0.1:{state.ListeningPort}";

        // Info endpoint works without authentication.
        var info = await LanSyncSource.GetInfoAsync(baseUrl);
        Assert.Equal(LanSyncDefaults.AppIdentifier, info.App);
        Assert.True(info.IsPairingActive);

        // Wrong PIN fails.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LanSyncSource.PairAsync(baseUrl, "000000" == state.ActivePairingPin ? "999999" : "000000", "Pixel"));

        // Correct PIN pairs and returns a bearer token.
        var pair = await LanSyncSource.PairAsync(baseUrl, state.ActivePairingPin!, "Pixel 9");
        Assert.False(string.IsNullOrWhiteSpace(pair.Token));
        Assert.Single(settingsService.Current.PairedMobileDevices);
        Assert.Equal("Pixel 9", settingsService.Current.PairedMobileDevices[0].DeviceName);

        // Unauthenticated manifest request is rejected.
        using (var unauthClient = new LanSyncSource(baseUrl, "invalid-token"))
        {
            await Assert.ThrowsAsync<SyncUnauthorizedException>(() => unauthClient.GetManifestAsync());
        }

        // Path traversal attempt on image endpoint is rejected with 400.
        using (var rawHttp = new HttpClient())
        {
            rawHttp.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", pair.Token);
            using var traversalResp = await rawHttp.GetAsync($"{baseUrl}/api/images/..%2Fsongs.json");
            Assert.Equal(HttpStatusCode.BadRequest, traversalResp.StatusCode);
        }

        // Full LibrarySyncService pull succeeds over loopback HTTP.
        using (var syncSource = new LanSyncSource(baseUrl, pair.Token))
        {
            var syncService = new LibrarySyncService(_mobilePaths, new FakeLoggingService());
            var result = await syncService.SyncAsync(syncSource);

            Assert.True(result.SongsUpdated);
            Assert.Equal(1, result.SongCount);
            Assert.Equal(1, result.ImagesDownloaded);
            Assert.Equal(pngBytes, await File.ReadAllBytesAsync(Path.Combine(_mobilePaths.ImagesDirectory, $"{imageId:D}.png")));
        }

        // Revoking the device immediately rejects future syncs.
        await server.RevokeDeviceAsync(pair.DeviceId);
        using (var revokedSource = new LanSyncSource(baseUrl, pair.Token))
        {
            await Assert.ThrowsAsync<SyncUnauthorizedException>(() => revokedSource.GetManifestAsync());
        }
    }
}
