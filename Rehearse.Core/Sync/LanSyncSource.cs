using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;

namespace Rehearse.Sync;

public sealed class LanSyncSource : ISyncSource, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly string _baseUrl;
    private readonly string _bearerToken;

    public LanSyncSource(string baseUrl, string bearerToken, HttpClient? httpClient = null)
    {
        _baseUrl = NormalizeBaseUrl(baseUrl);
        _bearerToken = bearerToken;
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    }

    public static string NormalizeBaseUrl(string hostOrUrl, int defaultPort = LanSyncDefaults.DefaultHttpPort)
    {
        var trimmed = hostOrUrl.Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(trimmed))
            throw new ArgumentException("Server address cannot be empty.", nameof(hostOrUrl));

        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = $"http://{trimmed}";
        }

        var builder = new UriBuilder(trimmed);
        if (builder.Port == 80 && !hostOrUrl.Contains(":80", StringComparison.Ordinal))
            builder.Port = defaultPort;

        return builder.Uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
    }

    public static async Task<ServerInfoResponse> GetInfoAsync(
        string baseUrl,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        var ownsClient = httpClient is null;
        var client = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        try
        {
            var url = $"{NormalizeBaseUrl(baseUrl)}/api/info";
            using var response = await client.GetAsync(url, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var info = await response.Content.ReadFromJsonAsync<ServerInfoResponse>(
                LanSyncDefaults.JsonOptions,
                cancellationToken).ConfigureAwait(false);

            return info ?? throw new InvalidDataException("Desktop server returned an empty info payload.");
        }
        finally
        {
            if (ownsClient)
                client.Dispose();
        }
    }

    public static async Task<PairResponse> PairAsync(
        string baseUrl,
        string pin,
        string deviceName,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        var ownsClient = httpClient is null;
        var client = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        try
        {
            var normalizedPin = new string(pin.Where(char.IsDigit).ToArray());
            var url = $"{NormalizeBaseUrl(baseUrl)}/api/pair";
            using var response = await client.PostAsJsonAsync(
                url,
                new PairRequest(normalizedPin, deviceName),
                LanSyncDefaults.JsonOptions,
                cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden)
            {
                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(errorBody)
                    ? "Invalid or expired pairing PIN."
                    : errorBody.Trim());
            }

            response.EnsureSuccessStatusCode();

            var pair = await response.Content.ReadFromJsonAsync<PairResponse>(
                LanSyncDefaults.JsonOptions,
                cancellationToken).ConfigureAwait(false);

            return pair ?? throw new InvalidDataException("Desktop server returned an empty pairing response.");
        }
        finally
        {
            if (ownsClient)
                client.Dispose();
        }
    }

    public async Task<SyncManifest> GetManifestAsync(CancellationToken cancellationToken = default)
    {
        using var request = CreateAuthenticatedRequest(HttpMethod.Get, "/api/manifest");
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        ThrowIfUnauthorizedOrFailed(response);

        var manifest = await response.Content.ReadFromJsonAsync<SyncManifest>(
            LanSyncDefaults.JsonOptions,
            cancellationToken).ConfigureAwait(false);

        return manifest ?? throw new InvalidDataException("Desktop server returned an empty manifest.");
    }

    public async Task<byte[]> DownloadSongsJsonAsync(CancellationToken cancellationToken = default)
    {
        using var request = CreateAuthenticatedRequest(HttpMethod.Get, "/api/songs");
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        ThrowIfUnauthorizedOrFailed(response);

        return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DownloadImageAsync(Guid imageId, Stream destination, CancellationToken cancellationToken = default)
    {
        using var request = CreateAuthenticatedRequest(HttpMethod.Get, $"/api/images/{imageId:D}");
        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        ThrowIfUnauthorizedOrFailed(response);

        await using var sourceStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await sourceStream.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
    }

    private HttpRequestMessage CreateAuthenticatedRequest(HttpMethod method, string relativePath)
    {
        var request = new HttpRequestMessage(method, $"{_baseUrl}{relativePath}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _bearerToken);
        return request;
    }

    private static void ThrowIfUnauthorizedOrFailed(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new SyncUnauthorizedException();

        response.EnsureSuccessStatusCode();
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
            _httpClient.Dispose();
    }
}
