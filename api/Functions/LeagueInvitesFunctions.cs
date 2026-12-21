using System.Net;
using Azure;
using Azure.Data.Tables;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using GameSwap.Functions.Storage;

namespace GameSwap.Functions.Functions;

public class LeagueInvitesFunctions
{
    private readonly TableServiceClient _svc;
    private readonly ILogger _log;

    private const string InvitesTableName = "GameSwapLeagueInvites";
    private const string MembershipsTableName = "GameSwapMemberships";

    public LeagueInvitesFunctions(ILoggerFactory lf, TableServiceClient tableServiceClient)
    {
        _log = lf.CreateLogger<LeagueInvitesFunctions>();
        _svc = tableServiceClient;
    }

    public record InviteTeam(string? division, string? teamId);
    public record CreateInviteReq(string? inviteEmail, string? role, int? expiresHours, InviteTeam? team);
    public record InviteDto(
        string leagueId,
        string inviteId,
        string inviteEmail,
        string role,
        string status,
        DateTimeOffset expiresUtc,
        InviteTeam? team,
        string? acceptUrl
    );

    [Function("CreateInvite_Admin")]
    public async Task<HttpResponseData> CreateAdmin(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "admin/invites")] HttpRequestData req)
    {
        return await CreateCore(req);
    }

    private async Task<HttpResponseData> CreateCore(HttpRequestData req)
    {
        try
        {
            var me = IdentityUtil.GetMe(req);
            var body = await HttpUtil.ReadJsonAsync<CreateInviteReq>(req);
            if (body is null) return ApiResponses.Error(req, HttpStatusCode.BadRequest, ErrorCodes.BAD_REQUEST, "Invalid JSON body");

            var leagueId = ApiGuards.RequireLeagueId(req);

            if (await ApiGuards.IsGlobalAdminAsync(_svc, me.UserId))
            {
                // ok
            }
            else
            {
                await ApiGuards.RequireLeagueAdminAsync(_svc, me.UserId, leagueId);
            }

            var email = (body.inviteEmail ?? "").Trim();
            var role = string.IsNullOrWhiteSpace(body.role) ? "LeagueAdmin" : body.role!.Trim();

            if (string.IsNullOrWhiteSpace(leagueId)) return ApiResponses.Error(req, HttpStatusCode.BadRequest, ErrorCodes.BAD_REQUEST, "leagueId is required");
            if (string.IsNullOrWhiteSpace(email)) return ApiResponses.Error(req, HttpStatusCode.BadRequest, ErrorCodes.BAD_REQUEST, "inviteEmail is required");

            var teamDivision = (body.team?.division ?? "").Trim();
            var teamId = (body.team?.teamId ?? "").Trim();
            if (string.Equals(role, Constants.Roles.Coach, StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(teamDivision) || !string.IsNullOrWhiteSpace(teamId))
                {
                    if (string.IsNullOrWhiteSpace(teamDivision) || string.IsNullOrWhiteSpace(teamId))
                        return ApiResponses.Error(req, HttpStatusCode.BadRequest, ErrorCodes.BAD_REQUEST, "team.division and team.teamId are required together.");
                    ApiGuards.EnsureValidTableKeyPart("division", teamDivision);
                    ApiGuards.EnsureValidTableKeyPart("teamId", teamId);
                }
            }
            else
            {
                teamDivision = "";
                teamId = "";
            }

            var inviteId = Guid.NewGuid().ToString("N");
            var expires = DateTimeOffset.UtcNow.AddHours(body.expiresHours ?? 168); // default 7 days

            var pk = $"LEAGUEINVITE|{leagueId}";
            var entity = new TableEntity(pk, inviteId)
            {
                ["LeagueId"] = leagueId,
                ["InviteEmail"] = email,
                ["Role"] = role,
                ["Status"] = "Sent",
                ["ExpiresUtc"] = expires,
                ["CreatedUtc"] = DateTimeOffset.UtcNow
            };
            if (!string.IsNullOrWhiteSpace(teamDivision)) entity["Division"] = teamDivision;
            if (!string.IsNullOrWhiteSpace(teamId)) entity["TeamId"] = teamId;

            var table = await TableClients.GetTableAsync(_svc, InvitesTableName);
            await table.AddEntityAsync(entity);

            return ApiResponses.Ok(req, ToDto(entity, BuildAcceptUrl(req, leagueId, inviteId, entity)), HttpStatusCode.Created);
        }
        catch (ApiGuards.HttpError ex)
        {
            return ApiResponses.FromHttpError(req, ex);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "CreateInvite_Admin failed");
            return ApiResponses.Error(req, HttpStatusCode.InternalServerError, ErrorCodes.INTERNAL_ERROR, "Internal Server Error");
        }
    }

    public record AcceptInviteReq(string? inviteId);

    [Function("AcceptInvite")]
    public async Task<HttpResponseData> Accept(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "invites/accept")] HttpRequestData req)
    {
        try
        {
            var me = IdentityUtil.GetMe(req);
            if (string.IsNullOrWhiteSpace(me.UserId) || me.UserId == "UNKNOWN")
                return ApiResponses.Error(req, HttpStatusCode.Unauthorized, ErrorCodes.UNAUTHENTICATED, "You must be signed in.");

            var body = await HttpUtil.ReadJsonAsync<AcceptInviteReq>(req);
            var leagueId = ApiGuards.RequireLeagueId(req);
            var inviteId = (body?.inviteId ?? "").Trim();

            if (string.IsNullOrWhiteSpace(inviteId))
                return ApiResponses.Error(req, HttpStatusCode.BadRequest, ErrorCodes.BAD_REQUEST, "inviteId is required");

            var pk = $"LEAGUEINVITE|{leagueId}";
            var table = await TableClients.GetTableAsync(_svc, InvitesTableName);
            TableEntity e;
            try { e = (await table.GetEntityAsync<TableEntity>(pk, inviteId)).Value; }
            catch (RequestFailedException ex) when (ex.Status == 404)
            {
                return ApiResponses.Error(req, HttpStatusCode.NotFound, ErrorCodes.NOT_FOUND, "invite not found");
            }

            var status = e.GetString("Status") ?? "Sent";
            var expires = e.GetDateTimeOffset("ExpiresUtc") ?? DateTimeOffset.MinValue;

            var alreadyAccepted = string.Equals(status, "Accepted", StringComparison.OrdinalIgnoreCase)
                && string.Equals(e.GetString("AcceptedUserId"), me.UserId, StringComparison.Ordinal);
            if (!alreadyAccepted && !string.Equals(status, "Sent", StringComparison.OrdinalIgnoreCase))
                return ApiResponses.Error(req, HttpStatusCode.Conflict, ErrorCodes.CONFLICT, $"invite not in Sent state (current: {status})");

            if (!alreadyAccepted && expires < DateTimeOffset.UtcNow)
            {
                e["Status"] = "Expired";
                await table.UpdateEntityAsync(e, e.ETag, TableUpdateMode.Replace);
                return ApiResponses.Error(req, HttpStatusCode.Gone, ErrorCodes.CONFLICT, "invite expired");
            }

            // Soft validation: if we know caller email, ensure it matches the invite email.
            var inviteEmail = (e.GetString("InviteEmail") ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(inviteEmail) &&
                !string.IsNullOrWhiteSpace(me.Email) &&
                !string.Equals(inviteEmail, me.Email, StringComparison.OrdinalIgnoreCase))
            {
                return ApiResponses.Error(req, HttpStatusCode.Forbidden, ErrorCodes.FORBIDDEN, "Invite email does not match caller.");
            }

            if (!alreadyAccepted)
            {
                e["Status"] = "Accepted";
                e["AcceptedBy"] = me.Email;
                e["AcceptedUserId"] = me.UserId;
                e["AcceptedUtc"] = DateTimeOffset.UtcNow;
                await table.UpdateEntityAsync(e, e.ETag, TableUpdateMode.Replace);
            }

            // Bootstrap membership row if we have a caller userId
            if (!string.IsNullOrWhiteSpace(me.UserId) && !me.UserId.Equals("UNKNOWN", StringComparison.OrdinalIgnoreCase))
            {
                var memberships = await TableClients.GetTableAsync(_svc, MembershipsTableName);
                var role = (e.GetString("Role") ?? "LeagueAdmin").Trim();

                var mem = new TableEntity(me.UserId, leagueId)
                {
                    ["UserId"] = me.UserId,
                    ["LeagueId"] = leagueId,
                    ["Role"] = role,
                    ["Email"] = me.Email,
                    ["CreatedUtc"] = DateTimeOffset.UtcNow
                };

                if (string.Equals(role, Constants.Roles.Coach, StringComparison.OrdinalIgnoreCase))
                {
                    var division = (e.GetString("Division") ?? "").Trim();
                    var teamId = (e.GetString("TeamId") ?? "").Trim();
                    if (!string.IsNullOrWhiteSpace(division) && !string.IsNullOrWhiteSpace(teamId))
                    {
                        mem["Division"] = division;
                        mem["TeamId"] = teamId;
                    }
                }

                await SaveCanonicalMembershipAsync(memberships, mem);
            }

            return ApiResponses.Ok(req, ToDto(e, BuildAcceptUrl(req, leagueId, inviteId, e)));
        }
        catch (ApiGuards.HttpError ex)
        {
            return ApiResponses.FromHttpError(req, ex);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "AcceptInvite failed");
            return ApiResponses.Error(req, HttpStatusCode.InternalServerError, ErrorCodes.INTERNAL_ERROR, "Internal Server Error");
        }
    }

    private static InviteDto ToDto(TableEntity e, string? acceptUrl) =>
        new(
            leagueId: e.GetString("LeagueId") ?? "",
            inviteId: e.RowKey,
            inviteEmail: e.GetString("InviteEmail") ?? "",
            role: e.GetString("Role") ?? "LeagueAdmin",
            status: e.GetString("Status") ?? "Sent",
            expiresUtc: e.GetDateTimeOffset("ExpiresUtc") ?? DateTimeOffset.MinValue,
            team: ToTeam(e),
            acceptUrl: acceptUrl
        );

    private static InviteTeam? ToTeam(TableEntity e)
    {
        var division = (e.GetString("Division") ?? "").Trim();
        var teamId = (e.GetString("TeamId") ?? "").Trim();
        if (string.IsNullOrWhiteSpace(division) || string.IsNullOrWhiteSpace(teamId)) return null;
        return new InviteTeam(division, teamId);
    }

    private static string BuildAcceptUrl(HttpRequestData req, string leagueId, string inviteId, TableEntity? invite = null)
    {
        var role = (invite?.GetString("Role") ?? "").Trim();
        var fragment = string.Equals(role, Constants.Roles.Coach, StringComparison.OrdinalIgnoreCase)
            ? "coach-setup"
            : "";
        var baseUri = new UriBuilder(req.Url)
        {
            Path = "/",
            Query = $"inviteId={Uri.EscapeDataString(inviteId)}&leagueId={Uri.EscapeDataString(leagueId)}",
            Fragment = fragment
        };
        return baseUri.Uri.ToString();
    }

    private static async Task SaveCanonicalMembershipAsync(TableClient memberships, TableEntity membership)
    {
        try
        {
            var existing = (await memberships.GetEntityAsync<TableEntity>(membership.PartitionKey, membership.RowKey)).Value;
            var replacement = new TableEntity(membership.PartitionKey, membership.RowKey)
            {
                ETag = existing.ETag
            };

            foreach (var kvp in existing)
            {
                if (string.Equals(kvp.Key, "PartitionKey", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(kvp.Key, "RowKey", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(kvp.Key, "Timestamp", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(kvp.Key, "CoachDivision", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(kvp.Key, "CoachTeamId", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                replacement[kvp.Key] = kvp.Value;
            }

            foreach (var kvp in membership)
            {
                if (string.Equals(kvp.Key, "PartitionKey", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(kvp.Key, "RowKey", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(kvp.Key, "Timestamp", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                replacement[kvp.Key] = kvp.Value;
            }

            await memberships.UpdateEntityAsync(replacement, existing.ETag, TableUpdateMode.Replace);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            await memberships.AddEntityAsync(membership);
        }
    }
}
