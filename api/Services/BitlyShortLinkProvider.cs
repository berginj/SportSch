using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace GameSwap.Functions.Services;

public interface IShortLinkProvider
{
    bool IsConfigured { get; }

    /// <summary>
    /// Returns a short URL for the long URL. Throws <see cref="ShortLinkException"/> when the provider fails.
    /// </summary>
    Task<string> ShortenAsync(string longUrl, CancellationToken cancellationToken = default);
}

public sealed class ShortLinkException : Exception
{
    public ShortLinkException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>
/// Server-side Bitly v4 adapter. The access token stays in app settings (BITLY_ACCESS_TOKEN) and is never sent to the browser.
/// Bitly returns the existing link for a long URL already shortened in the same group, and successful results are cached
/// in-process, so repeated requests do not create duplicate Bitly links.
/// </summary>
public sealed class BitlyShortLinkProvider : IShortLinkProvider
{
    public const string HttpClientName = "bitly";
    private const string ShortenEndpoint = "https://api-ssl.bitly.com/v4/shorten";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<BitlyShortLinkProvider> _logger;
    private readonly string? _accessToken;
    private readonly string? _groupGuid;
    private readonly string? _domain;
    private readonly ConcurrentDictionary<string, string> _cache = new(StringComparer.Ordinal);

    public BitlyShortLinkProvider(IHttpClientFactory httpClientFactory, IConfiguration configuration, ILogger<BitlyShortLinkProvider> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _accessToken = Clean(configuration["BITLY_ACCESS_TOKEN"] ?? configuration["Bitly:AccessToken"]);
        _groupGuid = Clean(configuration["BITLY_GROUP_GUID"] ?? configuration["Bitly:GroupGuid"]);
        _domain = Clean(configuration["BITLY_DOMAIN"] ?? configuration["Bitly:Domain"]);
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_accessToken);

    public async Task<string> ShortenAsync(string longUrl, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            throw new ShortLinkException("Bitly is not configured.");

        if (_cache.TryGetValue(longUrl, out var cached))
            return cached;

        var payload = new BitlyShortenRequest(longUrl, _domain, _groupGuid);
        using var request = new HttpRequestMessage(HttpMethod.Post, ShortenEndpoint)
        {
            Content = JsonContent.Create(payload, options: SerializerOptions)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);

        HttpResponseMessage response;
        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            response = await client.SendAsync(request, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "Bitly request failed");
            throw new ShortLinkException("Bitly request failed.", ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Bitly shorten returned HTTP {StatusCode}", (int)response.StatusCode);
                throw new ShortLinkException($"Bitly returned HTTP {(int)response.StatusCode}.");
            }

            BitlyShortenResponse? body;
            try
            {
                body = await response.Content.ReadFromJsonAsync<BitlyShortenResponse>(SerializerOptions, cancellationToken);
            }
            catch (JsonException ex)
            {
                throw new ShortLinkException("Bitly returned an unreadable response.", ex);
            }

            var link = Clean(body?.Link);
            if (link is null || !Uri.TryCreate(link, UriKind.Absolute, out var parsed) || parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp)
                throw new ShortLinkException("Bitly response did not include a valid link.");

            _cache[longUrl] = link;
            return link;
        }
    }

    private static string? Clean(string? value)
    {
        var trimmed = (value ?? "").Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private sealed record BitlyShortenRequest(
        [property: JsonPropertyName("long_url")] string LongUrl,
        [property: JsonPropertyName("domain")] string? Domain,
        [property: JsonPropertyName("group_guid")] string? GroupGuid);

    private sealed record BitlyShortenResponse(
        [property: JsonPropertyName("link")] string? Link);
}
