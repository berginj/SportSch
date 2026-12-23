using System.Net;
using GameSwap.Functions.Services;
using GameSwap.Functions.Storage;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;

namespace GameSwap.Functions.Functions;

public class ShareLinksFunctions
{
    private readonly IShareLinkService _shareLinks;
    private readonly ILogger _log;

    public ShareLinksFunctions(IShareLinkService shareLinks, ILoggerFactory loggerFactory)
    {
        _shareLinks = shareLinks;
        _log = loggerFactory.CreateLogger<ShareLinksFunctions>();
    }

    public record ShortenShareLinksReq(List<string>? urls);

    [Function("ShortenShareLinks")]
    public async Task<HttpResponseData> Shorten(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "share-links/shorten")] HttpRequestData req)
    {
        try
        {
            var leagueId = ApiGuards.RequireLeagueId(req);
            var me = IdentityUtil.GetMe(req);
            var body = await HttpUtil.ReadJsonAsync<ShortenShareLinksReq>(req)
                ?? throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Invalid JSON body.");

            var result = await _shareLinks.ShortenCoachSetupLinksAsync(me.UserId, leagueId, req.Url.Host, body.urls);
            return ApiResponses.Ok(req, new
            {
                configured = result.Configured,
                provider = result.Provider,
                items = result.Items.Select(i => new
                {
                    url = i.Url,
                    shortUrl = i.ShortUrl,
                    shortened = i.Shortened,
                    reason = i.Reason
                })
            });
        }
        catch (ApiGuards.HttpError ex)
        {
            return ApiResponses.FromHttpError(req, ex);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "ShortenShareLinks failed");
            return ApiResponses.Error(req, HttpStatusCode.InternalServerError, ErrorCodes.INTERNAL_ERROR, "Internal Server Error");
        }
    }
}
