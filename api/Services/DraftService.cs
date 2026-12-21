using System.Text;
using GameSwap.Functions.Models;
using GameSwap.Functions.Repositories;
using GameSwap.Functions.Storage;

namespace GameSwap.Functions.Services;

public interface IDraftService
{
    Task<DraftView> GetAsync(string season, string division, string user, CorrelationContext context);
    Task<DraftView> ConfigureAsync(string season, string division, DraftSetup request, string user, CorrelationContext context);
    Task<DraftImportResult> ImportAsync(string season, string division, string fileName, byte[] content, string user, CorrelationContext context);
    Task<DraftView> StartAsync(string season, string division, string user, CorrelationContext context);
    Task<DraftView> PickAsync(string season, string division, DraftPickRequest request, string user, CorrelationContext context);
    Task<DraftView> PrioritiesAsync(string season, string division, DraftPriorityRequest request, string user, CorrelationContext context);
    Task<DraftView> ControlAsync(string season, string division, DraftControlRequest request, string user, CorrelationContext context);
    Task<string> ExportAsync(string season, string division, string teamId, string user, CorrelationContext context);
}

public sealed class DraftService(IDraftRepository repository, IMembershipRepository memberships, ITeamRepository teams) : IDraftService
{
    public async Task<DraftView> GetAsync(string season, string division, string user, CorrelationContext context)
    {
        var actor = await Actor(user, context.LeagueId, division);
        var (state, _) = await repository.GetAsync(context.LeagueId, Scope(season), Scope(division));
        if (actor.Coach && state.TeamIds.Count > 0 && !state.TeamIds.Any(id => id.Equals(actor.Team, StringComparison.OrdinalIgnoreCase)))
            throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "This team is not participating in the draft.");
        var available = await Teams(context.LeagueId, division);
        var players = (await repository.PlayersAsync(context.LeagueId, state.RosterImportId)).OrderBy(x => x.Rank ?? int.MaxValue).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var priorities = actor.Coach ? await repository.PrioritiesAsync(context.LeagueId, Scope(season), Scope(division), user) : [];
        return new(season, division, state.Status, state.TeamIds.Select(id => available.FirstOrDefault(t => t.TeamId.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? new DraftTeam(id, id)).ToList(), available, players, state.Picks, priorities, state.Rounds, Turn(state, state.Picks.Count), Turn(state, state.Picks.Count + 1), actor.Team, actor.Admin);
    }

    public async Task<DraftView> ConfigureAsync(string season, string division, DraftSetup request, string user, CorrelationContext context)
    {
        await Admin(user, context.LeagueId);
        var available = await Teams(context.LeagueId, division);
        var ids = request.TeamIds ?? [];
        if (ids.Count < 2 || ids.Any(string.IsNullOrWhiteSpace) || ids.Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != ids.Count || ids.Any(id => !available.Any(t => t.TeamId.Equals(id, StringComparison.OrdinalIgnoreCase))))
            throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Enter at least two distinct participating teams from this division.");
        if (request.Rounds is null or < 1 or > 20) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Rounds must be between 1 and 20.");
        await Change(context.LeagueId, season, division, state =>
        {
            if (state.Status != "setup") throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "The draft order is locked after starting.");
            if (request.Rounds!.Value * ids.Count > 150) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "A draft supports at most 150 picks.");
            state.TeamIds = ids.Select(x => available.First(t => t.TeamId.Equals(x.Trim(), StringComparison.OrdinalIgnoreCase)).TeamId).ToList();
            state.Rounds = request.Rounds.Value;
        });
        return await GetAsync(season, division, user, context);
    }

    public async Task<DraftImportResult> ImportAsync(string season, string division, string fileName, byte[] content, string user, CorrelationContext context)
    {
        await Admin(user, context.LeagueId);
        if (content.Length == 0 || content.Length > 5 * 1024 * 1024) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Upload a nonempty CSV or .xlsx file up to 5 MB.");
        var rows = ReadRows(fileName, content);
        var parsed = Parse(rows);
        if (parsed.Errors.Count > 0) return parsed;
        var id = Guid.NewGuid().ToString("N");
        var (state, _) = await repository.GetAsync(context.LeagueId, Scope(season), Scope(division));
        if (state.Status != "setup") throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Roster import is locked after starting.");
        var players = BuildPlayers(rows);
        string? previous = null;
        try
        {
            await repository.ImportPlayersAsync(context.LeagueId, id, players);
            await Change(context.LeagueId, season, division, current =>
            {
                if (current.Status != "setup") throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Roster import is locked after starting.");
                previous = current.RosterImportId;
                current.RosterImportId = id;
            });
        }
        catch
        {
            await repository.DeleteImportAsync(context.LeagueId, id);
            throw;
        }
        if (!string.IsNullOrWhiteSpace(previous)) await repository.DeleteImportAsync(context.LeagueId, previous);
        return parsed;
    }

    public async Task<DraftView> StartAsync(string season, string division, string user, CorrelationContext context)
    {
        await Admin(user, context.LeagueId);
        await Change(context.LeagueId, season, division, state =>
        {
            if (state.Status != "setup") throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Draft is already started.");
            if (state.TeamIds.Count < 2 || state.RosterImportId == "") throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Configure at least two teams and import a roster before starting.");
            state.Status = "active";
        }, async state =>
        {
            var players = await repository.PlayersAsync(context.LeagueId, state.RosterImportId);
            if (players.Count < state.TeamIds.Count * state.Rounds) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "The roster must contain enough players for every configured pick.");
        });
        return await GetAsync(season, division, user, context);
    }

    public async Task<DraftView> PickAsync(string season, string division, DraftPickRequest request, string user, CorrelationContext context)
    {
        var actor = await Actor(user, context.LeagueId, division);
        await Change(context.LeagueId, season, division, state =>
        {
            var turn = Turn(state, state.Picks.Count);
            if (state.Status != "active" || turn is null) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "The draft is not accepting picks.");
            if (request.ExpectedPick != turn.Overall) throw new ApiGuards.HttpError(409, ErrorCodes.CONCURRENT_MODIFICATION, "The pick has advanced; refresh the board.");
            if (!actor.Coach || !actor.Team.Equals(turn.TeamId, StringComparison.OrdinalIgnoreCase)) throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "It is not your team's turn.");
            var id = (request.PlayerId ?? "").Trim();
            if (id == "" || state.Picks.Any(p => !p.Skipped && string.Equals(p.PlayerId, id, StringComparison.OrdinalIgnoreCase))) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Player is already selected or invalid.");
            state.Picks.Add(new(turn.Overall, turn.Round, turn.PickInRound, turn.TeamId, id, DateTimeOffset.UtcNow));
            if (state.Picks.Count >= state.TeamIds.Count * state.Rounds) state.Status = "completed";
        }, async state =>
        {
            var id = (request.PlayerId ?? "").Trim();
            var players = await repository.PlayersAsync(context.LeagueId, state.RosterImportId);
            var player = players.FirstOrDefault(p => p.PlayerId.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (player is null) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Player is not in this draft roster.");
            state.Picks[^1] = state.Picks[^1] with { PlayerId = player.PlayerId };
        });
        return await GetAsync(season, division, user, context);
    }

    public async Task<DraftView> PrioritiesAsync(string season, string division, DraftPriorityRequest request, string user, CorrelationContext context)
    {
        var actor = await Actor(user, context.LeagueId, division);
        if (!actor.Coach) throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "Only coaches can save personal priorities.");
        var (state, _) = await repository.GetAsync(context.LeagueId, Scope(season), Scope(division));
        if (state.TeamIds.Count > 0 && !state.TeamIds.Any(id => id.Equals(actor.Team, StringComparison.OrdinalIgnoreCase)))
            throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "This team is not participating in the draft.");
        var players = await repository.PlayersAsync(context.LeagueId, state.RosterImportId);
        var ids = request.PlayerIds ?? [];
        if (ids.Count > 1000 || ids.Any(string.IsNullOrWhiteSpace) || ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() != ids.Count || ids.Any(id => !players.Any(p => p.PlayerId.Equals(id, StringComparison.OrdinalIgnoreCase))))
            throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Priorities must be distinct players from this roster.");
        await repository.SavePrioritiesAsync(context.LeagueId, Scope(season), Scope(division), user, ids);
        return await GetAsync(season, division, user, context);
    }

    public async Task<DraftView> ControlAsync(string season, string division, DraftControlRequest request, string user, CorrelationContext context)
    {
        await Admin(user, context.LeagueId);
        var action = (request.Action ?? "").Trim().ToLowerInvariant();
        if (action is not ("pause" or "resume" or "skip")) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Action must be pause, resume or skip.");
        await Change(context.LeagueId, season, division, state =>
        {
            if (action == "pause")
            {
                if (state.Status != "active") throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Only an active draft can be paused.");
                state.Status = "paused";
            }
            else if (action == "resume")
            {
                if (state.Status != "paused") throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Only a paused draft can be resumed.");
                state.Status = "active";
            }
            else
            {
                var turn = Turn(state, state.Picks.Count);
                if (state.Status is not ("active" or "paused") || turn is null) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "There is no turn to skip.");
                if (request.ExpectedPick != turn.Overall) throw new ApiGuards.HttpError(409, ErrorCodes.CONCURRENT_MODIFICATION, "The pick has advanced; refresh the board.");
                state.Picks.Add(new(turn.Overall, turn.Round, turn.PickInRound, turn.TeamId, null, DateTimeOffset.UtcNow, true, user));
                if (state.Picks.Count >= state.TeamIds.Count * state.Rounds) state.Status = "completed";
            }
        });
        return await GetAsync(season, division, user, context);
    }

    public async Task<string> ExportAsync(string season, string division, string teamId, string user, CorrelationContext context)
    {
        var actor = await Actor(user, context.LeagueId, division);
        if (!actor.Admin && !actor.Team.Equals(teamId, StringComparison.OrdinalIgnoreCase)) throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "Coaches can export only their own team's roster.");
        var (state, _) = await repository.GetAsync(context.LeagueId, Scope(season), Scope(division));
        if (!state.TeamIds.Any(id => id.Equals(teamId, StringComparison.OrdinalIgnoreCase))) throw new ApiGuards.HttpError(404, ErrorCodes.TEAM_NOT_FOUND, "Team is not participating in this draft.");
        var players = (await repository.PlayersAsync(context.LeagueId, state.RosterImportId)).ToDictionary(p => p.PlayerId, StringComparer.OrdinalIgnoreCase);
        var csv = new StringBuilder("teamId,overall,round,playerId,name\n");
        foreach (var pick in state.Picks.Where(p => !p.Skipped && p.TeamId.Equals(teamId, StringComparison.OrdinalIgnoreCase) && p.PlayerId is not null).OrderBy(p => p.Overall))
        {
            var player = players.GetValueOrDefault(pick.PlayerId!);
            csv.AppendLine($"{Csv(teamId)},{pick.Overall},{pick.Round},{Csv(pick.PlayerId!)},{Csv(player?.Name ?? "")}");
        }
        return csv.ToString();
    }

    private static string Csv(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

    private async Task Change(string league, string season, string division, Action<DraftBoardState> apply, Func<DraftBoardState, Task>? validate = null)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var (state, etag) = await repository.GetAsync(league, Scope(season), Scope(division));
            apply(state);
            if (validate is not null) await validate(state);
            if (await repository.SaveAsync(league, Scope(season), Scope(division), state, etag)) return;
        }
        throw new ApiGuards.HttpError(409, ErrorCodes.CONCURRENT_MODIFICATION, "The board changed. Refresh and try again.");
    }

    private async Task<(bool Admin, bool Coach, string Team)> Actor(string user, string league, string division)
    {
        if (string.IsNullOrWhiteSpace(user) || user == "UNKNOWN") throw new ApiGuards.HttpError(401, ErrorCodes.UNAUTHENTICATED, "Not authenticated.");
        var member = await memberships.GetMembershipAsync(user, league);
        var global = await memberships.IsGlobalAdminAsync(user);
        var admin = global || (member?.GetString("Role") ?? "") == Constants.Roles.LeagueAdmin;
        if (admin) return (true, false, "");
        if ((member?.GetString("Role") ?? "") != Constants.Roles.Coach) throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "Coach or commissioner access required.");
        if (!(member!.GetString("Division") ?? "").Equals(division, StringComparison.OrdinalIgnoreCase)) throw new ApiGuards.HttpError(403, ErrorCodes.DIVISION_MISMATCH, "This board belongs to another division.");
        var team = member.GetString("TeamId") ?? "";
        if (team == "") throw new ApiGuards.HttpError(403, ErrorCodes.COACH_TEAM_REQUIRED, "Assign a team to this coach.");
        return (false, true, team);
    }

    private async Task Admin(string user, string league)
    {
        if (string.IsNullOrWhiteSpace(user) || user == "UNKNOWN") throw new ApiGuards.HttpError(401, ErrorCodes.UNAUTHENTICATED, "Not authenticated.");
        var member = await memberships.GetMembershipAsync(user, league);
        if (!await memberships.IsGlobalAdminAsync(user) && (member?.GetString("Role") ?? "") != Constants.Roles.LeagueAdmin) throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "Commissioner access required.");
    }

    private async Task<List<DraftTeam>> Teams(string league, string division)
        => (await teams.QueryTeamsByDivisionAsync(league, division)).Select(t => new DraftTeam(t.RowKey, t.GetString("Name") ?? t.RowKey)).OrderBy(t => t.Name).ToList();

    public static DraftTurn? Turn(DraftBoardState state, int index)
    {
        if (state.TeamIds.Count == 0 || index < 0 || index >= state.TeamIds.Count * state.Rounds) return null;
        var round = index / state.TeamIds.Count + 1;
        var offset = index % state.TeamIds.Count;
        return new(index + 1, round, offset + 1, state.TeamIds[round % 2 == 1 ? offset : state.TeamIds.Count - 1 - offset]);
    }

    public static DraftImportResult Parse(List<string[]> rows)
    {
        var errors = new List<ImportRowError>();
        if (rows.Count < 2) return new(0, [new(1, "Provide a header and at least one player.")]);
        var headers = CsvMini.HeaderIndex(rows[0]);
        if (!headers.ContainsKey("playerid") || !headers.ContainsKey("name")) return new(0, [new(1, "Required columns: playerId,name. Optional: rank.")]);
        if (rows.Count - 1 > 1000) return new(0, [new(1, "A roster supports at most 1000 players.")]);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var count = 0;
        for (var i = 1; i < rows.Count; i++)
        {
            var row = rows[i];
            if (CsvMini.IsBlankRow(row)) continue;
            var id = CsvMini.Get(row, headers, "playerId").Trim();
            var name = CsvMini.Get(row, headers, "name").Trim();
            var rank = CsvMini.Get(row, headers, "rank").Trim();
            if (id == "" || id.Length > 64 || name == "" || name.Length > 100) errors.Add(new(i + 1, "playerId (max 64) and name (max 100) are required."));
            if (id != "" && !seen.Add(id)) errors.Add(new(i + 1, $"Duplicate playerId: {id}."));
            if (rank != "" && (!int.TryParse(rank, out var value) || value < 1 || value > 1000)) errors.Add(new(i + 1, "Rank must be a number from 1 to 1000."));
            count++;
        }
        if (count == 0) errors.Add(new(1, "No players found."));
        return new(errors.Count == 0 ? count : 0, errors);
    }

    private static List<DraftPlayer> BuildPlayers(List<string[]> rows)
    {
        var headers = CsvMini.HeaderIndex(rows[0]);
        return rows.Skip(1).Where(r => !CsvMini.IsBlankRow(r)).Select(r => new DraftPlayer(CsvMini.Get(r, headers, "playerId").Trim(), CsvMini.Get(r, headers, "name").Trim(),
            int.TryParse(CsvMini.Get(r, headers, "rank"), out var rank) ? rank : null)).ToList();
    }

    private static List<string[]> ReadRows(string fileName, byte[] content)
    {
        if (fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) return CsvMini.Parse(Encoding.UTF8.GetString(content).TrimStart('\uFEFF'));
        if (!fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Upload a .csv or .xlsx file.");
        try
        {
            var sheet = FieldInventoryImportService.WorkbookXlsxReader.Read(new MemoryStream(content), "", "roster").Sheets.FirstOrDefault(x => !x.IsHidden) ?? throw new InvalidOperationException("No worksheet.");
            var header = Enumerable.Range(1, sheet.MaxColumn).Select(c => sheet.CellsByIndex.TryGetValue((1, c), out var cell) ? cell.Value : "").ToArray();
            var rows = new List<string[]> { header };
            if (sheet.MaxRow > 1001) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "A roster supports at most 1000 players.");
            for (var r = 2; r <= sheet.MaxRow; r++) rows.Add(Enumerable.Range(1, sheet.MaxColumn).Select(c => sheet.CellsByIndex.TryGetValue((r, c), out var cell) ? cell.Value : "").ToArray());
            return rows;
        }
        catch (ApiGuards.HttpError) { throw; }
        catch (Exception) { throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Could not read the .xlsx workbook."); }
    }

    private static string Scope(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > 80) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Season and division are required (max 80 characters).");
        ApiGuards.EnsureValidTableKeyPart("scope", value.Trim());
        return value.Trim();
    }
}
