using System.Net;
using GameSwap.Functions.Models;
using GameSwap.Functions.Services;
using GameSwap.Functions.Storage;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Attributes;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Enums;
using Microsoft.OpenApi.Models;

namespace GameSwap.Functions.Functions;

public sealed class DraftFunctions(IDraftService service)
{
    [Function("GetDraftBoard")]
    [OpenApiOperation(operationId: "GetDraftBoard", tags: new[] { "Draft" })]
    [OpenApiSecurity("league_id_header", SecuritySchemeType.ApiKey, In = OpenApiSecurityLocationType.Header, Name = "x-league-id")]
    public Task<HttpResponseData> Get([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "draft")] HttpRequestData req)
        => Execute(req, async (season, division, user, context) => await service.GetAsync(season, division, user, context));

    [Function("ConfigureDraftBoard")]
    [OpenApiOperation(operationId: "ConfigureDraftBoard", tags: new[] { "Draft" })]
    [OpenApiSecurity("league_id_header", SecuritySchemeType.ApiKey, In = OpenApiSecurityLocationType.Header, Name = "x-league-id")]
    public Task<HttpResponseData> Configure([HttpTrigger(AuthorizationLevel.Anonymous, "put", Route = "draft")] HttpRequestData req)
        => Execute(req, async (season, division, user, context) => await service.ConfigureAsync(season, division, await req.ReadFromJsonAsync<DraftSetup>() ?? throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Invalid JSON body."), user, context));

    [Function("ImportDraftRoster")]
    [OpenApiOperation(operationId: "ImportDraftRoster", tags: new[] { "Draft" })]
    [OpenApiSecurity("league_id_header", SecuritySchemeType.ApiKey, In = OpenApiSecurityLocationType.Header, Name = "x-league-id")]
    public async Task<HttpResponseData> Import([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "draft/roster")] HttpRequestData req)
    {
        try
        {
            var context = CorrelationContext.FromRequest(req, ApiGuards.RequireLeagueId(req));
            var season = ApiGuards.GetQueryParam(req, "season") ?? "";
            var division = ApiGuards.GetQueryParam(req, "division") ?? "";
            var form = await MultipartFormDataReader.ReadAsync(req);
            var file = form.Files.FirstOrDefault(x => x.Name == "file") ?? form.Files.FirstOrDefault() ?? throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Upload a roster file.");
            return ApiResponses.Ok(req, await service.ImportAsync(season, division, file.FileName, file.Content, context.UserId, context));
        }
        catch (ApiGuards.HttpError e) { return ApiResponses.FromHttpError(req, e); }
    }

    [Function("StartDraftBoard")]
    [OpenApiOperation(operationId: "StartDraftBoard", tags: new[] { "Draft" })]
    [OpenApiSecurity("league_id_header", SecuritySchemeType.ApiKey, In = OpenApiSecurityLocationType.Header, Name = "x-league-id")]
    public Task<HttpResponseData> Start([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "draft/start")] HttpRequestData req)
        => Execute(req, async (season, division, user, context) => await service.StartAsync(season, division, user, context));

    [Function("PickDraftPlayer")]
    [OpenApiOperation(operationId: "PickDraftPlayer", tags: new[] { "Draft" })]
    [OpenApiSecurity("league_id_header", SecuritySchemeType.ApiKey, In = OpenApiSecurityLocationType.Header, Name = "x-league-id")]
    public Task<HttpResponseData> Pick([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "draft/picks")] HttpRequestData req)
        => Execute(req, async (season, division, user, context) => await service.PickAsync(season, division, await req.ReadFromJsonAsync<DraftPickRequest>() ?? throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Invalid JSON body."), user, context));

    [Function("SaveDraftPriorities")]
    [OpenApiOperation(operationId: "SaveDraftPriorities", tags: new[] { "Draft" })]
    [OpenApiSecurity("league_id_header", SecuritySchemeType.ApiKey, In = OpenApiSecurityLocationType.Header, Name = "x-league-id")]
    public Task<HttpResponseData> Priorities([HttpTrigger(AuthorizationLevel.Anonymous, "put", Route = "draft/priorities")] HttpRequestData req)
        => Execute(req, async (season, division, user, context) => await service.PrioritiesAsync(season, division, await req.ReadFromJsonAsync<DraftPriorityRequest>() ?? throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Invalid JSON body."), user, context));

    [Function("ControlDraftBoard")]
    [OpenApiOperation(operationId: "ControlDraftBoard", tags: new[] { "Draft" })]
    [OpenApiSecurity("league_id_header", SecuritySchemeType.ApiKey, In = OpenApiSecurityLocationType.Header, Name = "x-league-id")]
    public Task<HttpResponseData> Control([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "draft/control")] HttpRequestData req)
        => Execute(req, async (season, division, user, context) => await service.ControlAsync(season, division, await req.ReadFromJsonAsync<DraftControlRequest>() ?? throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Invalid JSON body."), user, context));

    [Function("PlaceDraftPlayer")]
    [OpenApiOperation(operationId: "PlaceDraftPlayer", tags: new[] { "Draft" })]
    [OpenApiSecurity("league_id_header", SecuritySchemeType.ApiKey, In = OpenApiSecurityLocationType.Header, Name = "x-league-id")]
    public Task<HttpResponseData> Place([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "draft/placements")] HttpRequestData req)
        => Execute(req, async (season, division, user, context) => await service.PlaceAsync(season, division, await req.ReadFromJsonAsync<DraftPlacementRequest>() ?? throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Invalid JSON body."), user, context));

    [Function("ExportDraftRoster")]
    [OpenApiOperation(operationId: "ExportDraftRoster", tags: new[] { "Draft" })]
    [OpenApiSecurity("league_id_header", SecuritySchemeType.ApiKey, In = OpenApiSecurityLocationType.Header, Name = "x-league-id")]
    public async Task<HttpResponseData> Export([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "draft/export")] HttpRequestData req)
    {
        try
        {
            var context = CorrelationContext.FromRequest(req, ApiGuards.RequireLeagueId(req));
            var csv = await service.ExportAsync(ApiGuards.GetQueryParam(req, "season") ?? "", ApiGuards.GetQueryParam(req, "division") ?? "", ApiGuards.GetQueryParam(req, "teamId") ?? "", context.UserId, context);
            return ApiResponses.Ok(req, new { csv });
        }
        catch (ApiGuards.HttpError e) { return ApiResponses.FromHttpError(req, e); }
    }

    private static async Task<HttpResponseData> Execute(HttpRequestData req, Func<string, string, string, CorrelationContext, Task<DraftView>> action)
    {
        try
        {
            var context = CorrelationContext.FromRequest(req, ApiGuards.RequireLeagueId(req));
            return ApiResponses.Ok(req, await action(ApiGuards.GetQueryParam(req, "season") ?? "", ApiGuards.GetQueryParam(req, "division") ?? "", context.UserId, context));
        }
        catch (ApiGuards.HttpError e) { return ApiResponses.FromHttpError(req, e); }
    }
}
