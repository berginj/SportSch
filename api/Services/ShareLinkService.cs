using GameSwap.Functions.Storage;
using Microsoft.Extensions.Configuration;

namespace GameSwap.Functions.Services;

public record ShareLinkItem(string Url, string? ShortUrl, bool Shortened, string? Reason);

public record ShareLinkShortenResult(bool Configured, string Provider, List<ShareLinkItem> Items);

public interface IShareLinkService
{
    Task<ShareLinkShortenResult> ShortenCoachSetupLinksAsync(
        string userId,
        string leagueId,
        string requestHost,
        IReadOnlyList<string>? urls,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Shortens externally shareable SportSch links. Only coach onboarding links
/// (/?leagueId=..&amp;teamId=..#coach-setup) are eligible: they carry no bearer secret and still require sign-in.
/// Invite links (inviteId acts as a bearer token) and every other URL shape are rejected so they are never sent to Bitly.
/// </summary>
public class ShareLinkService : IShareLinkService
{
    public const int MaxUrlsPerRequest = 500;
    public const string ReasonNotConfigured = "BITLY_NOT_CONFIGURED";
    public const string ReasonUnavailable = "BITLY_UNAVAILABLE";
    private const string CoachSetupFragment = "#coach-setup";
    private const int MaxConcurrentProviderCalls = 4;

    private readonly IShortLinkProvider _provider;
    private readonly IAuthorizationService _authorization;
    private readonly HashSet<string> _extraAllowedHosts;

    public ShareLinkService(IShortLinkProvider provider, IAuthorizationService authorization, IConfiguration configuration)
    {
        _provider = provider;
        _authorization = authorization;
        _extraAllowedHosts = new HashSet<string>(
            (configuration["GAMESWAP_SHARE_LINK_HOSTS"] ?? "")
                .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.OrdinalIgnoreCase);
    }

    public async Task<ShareLinkShortenResult> ShortenCoachSetupLinksAsync(
        string userId,
        string leagueId,
        string requestHost,
        IReadOnlyList<string>? urls,
        CancellationToken cancellationToken = default)
    {
        var role = await _authorization.GetUserRoleAsync(userId, leagueId);
        if (!string.Equals(role, Constants.Roles.LeagueAdmin, StringComparison.Ordinal))
            throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "League admin access is required to create share links.");

        var input = (urls ?? Array.Empty<string>())
            .Select(u => (u ?? "").Trim())
            .Where(u => u.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (input.Count == 0)
            throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "urls is required.");
        if (input.Count > MaxUrlsPerRequest)
            throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, $"At most {MaxUrlsPerRequest} urls can be shortened per request.");

        var canonical = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var url in input)
        {
            var normalized = NormalizeCoachSetupLink(url, leagueId, requestHost);
            if (normalized is null)
            {
                throw new ApiGuards.HttpError(400, ErrorCodes.INVALID_INPUT,
                    "Only coach onboarding links for this league can be shortened. Invite links and other URLs are never sent to the link shortener.");
            }
            canonical[url] = normalized;
        }

        if (!_provider.IsConfigured)
        {
            return new ShareLinkShortenResult(false, "bitly",
                input.Select(u => new ShareLinkItem(u, null, false, ReasonNotConfigured)).ToList());
        }

        using var gate = new SemaphoreSlim(MaxConcurrentProviderCalls);
        var tasks = input.Select(async url =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                var shortUrl = await _provider.ShortenAsync(canonical[url], cancellationToken);
                return new ShareLinkItem(url, shortUrl, true, null);
            }
            catch (ShortLinkException)
            {
                return new ShareLinkItem(url, null, false, ReasonUnavailable);
            }
            finally
            {
                gate.Release();
            }
        });

        var items = await Task.WhenAll(tasks);
        return new ShareLinkShortenResult(true, "bitly", items.ToList());
    }

    /// <summary>
    /// Returns the canonical coach onboarding URL, or null when the URL is not a share-safe coach onboarding link.
    /// </summary>
    private string? NormalizeCoachSetupLink(string url, string leagueId, string requestHost)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return null;

        var isLoopback = uri.IsLoopback;
        if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && isLoopback)) return null;
        if (!IsAllowedHost(uri, requestHost)) return null;
        if (uri.AbsolutePath != "/") return null;
        if (!string.Equals(uri.Fragment, CoachSetupFragment, StringComparison.Ordinal)) return null;

        var query = uri.Query.TrimStart('?');
        if (query.Length == 0) return null;

        string? linkLeagueId = null;
        string? teamId = null;
        foreach (var part in query.Split('&'))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) return null;
            var key = Uri.UnescapeDataString(part[..eq]);
            var value = Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' ')).Trim();
            if (value.Length == 0) return null;

            if (key == "leagueId" && linkLeagueId is null) linkLeagueId = value;
            else if (key == "teamId" && teamId is null) teamId = value;
            else return null;
        }

        if (linkLeagueId is null || teamId is null) return null;
        if (!string.Equals(linkLeagueId, leagueId, StringComparison.Ordinal)) return null;

        return $"{uri.Scheme}://{uri.Authority}/?leagueId={Uri.EscapeDataString(linkLeagueId)}&teamId={Uri.EscapeDataString(teamId)}{CoachSetupFragment}";
    }

    private bool IsAllowedHost(Uri uri, string requestHost)
    {
        var host = uri.Host;
        if (!string.IsNullOrWhiteSpace(requestHost) && string.Equals(host, requestHost.Trim(), StringComparison.OrdinalIgnoreCase))
            return true;
        if (_extraAllowedHosts.Contains(host))
            return true;

        // Local dev: Vite (5173) and Functions (7071) run on different loopback ports.
        return uri.IsLoopback && Uri.TryCreate($"http://{requestHost}", UriKind.Absolute, out var req) && req.IsLoopback;
    }
}
