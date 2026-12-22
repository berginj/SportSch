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

public sealed class PracticeSignupFunctions(IPracticeSignupService service)
{
    [Function("GetPracticeSignup")]
    [OpenApiOperation(operationId: "GetPracticeSignup", tags: new[] { "Practice Signup" })]
    [OpenApiSecurity("league_id_header", SecuritySchemeType.ApiKey, In = OpenApiSecurityLocationType.Header, Name = "x-league-id")]
    public async Task<HttpResponseData> Get([HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "practice-signup")] HttpRequestData req)
        => await Execute(req, async () => await service.GetAsync(ApiGuards.GetQueryParam(req, "season"), IdentityUtil.GetMe(req).UserId, CorrelationContext.FromRequest(req, ApiGuards.RequireLeagueId(req)), ApiGuards.GetQueryParam(req, "division")));

    [Function("SavePracticeSignup")]
    [OpenApiOperation(operationId: "SavePracticeSignup", tags: new[] { "Practice Signup" })]
    [OpenApiSecurity("league_id_header", SecuritySchemeType.ApiKey, In = OpenApiSecurityLocationType.Header, Name = "x-league-id")]
    public async Task<HttpResponseData> Save([HttpTrigger(AuthorizationLevel.Anonymous, "put", Route = "practice-signup")] HttpRequestData req)
        => await Execute(req, async () =>
        {
            var body = await req.ReadFromJsonAsync<PracticePreferenceSave>() ?? throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Invalid JSON body.");
            var season = ApiGuards.GetQueryParam(req, "season") ?? "";
            return await service.SaveAsync(season, body, IdentityUtil.GetMe(req).UserId, CorrelationContext.FromRequest(req, ApiGuards.RequireLeagueId(req)));
        });

    [Function("AssignPracticeSignup")]
    [OpenApiOperation(operationId: "AssignPracticeSignup", tags: new[] { "Practice Signup" })]
    [OpenApiSecurity("league_id_header", SecuritySchemeType.ApiKey, In = OpenApiSecurityLocationType.Header, Name = "x-league-id")]
    public async Task<HttpResponseData> Assign([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "practice-signup/assignments")] HttpRequestData req)
        => await Execute(req, async () =>
        {
            var body = await req.ReadFromJsonAsync<PracticeAssignmentRequest>() ?? throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Invalid JSON body.");
            return await service.AssignAsync(ApiGuards.GetQueryParam(req, "season") ?? "", body, IdentityUtil.GetMe(req).UserId, CorrelationContext.FromRequest(req, ApiGuards.RequireLeagueId(req)));
        });

    private static async Task<HttpResponseData> Execute(HttpRequestData req, Func<Task<PracticePreferenceView>> action)
    {
        try { return ApiResponses.Ok(req, await action()); }
        catch (ApiGuards.HttpError e) { return ApiResponses.FromHttpError(req, e); }
    }
}
