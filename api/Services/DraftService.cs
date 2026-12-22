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
    Task<DraftView> PlaceAsync(string season, string division, DraftPlacementRequest request, string user, CorrelationContext context);
}

public sealed class DraftService(IDraftRepository repository, IMembershipRepository memberships, ITeamRepository teams, TimeProvider? clock = null, IPracticeSignupRepository? practice = null) : IDraftService
{
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private DateTimeOffset Now => clock.GetUtcNow();

    public async Task<DraftView> GetAsync(string season, string division, string user, CorrelationContext context)
    {
        var actor = await Actor(user, context.LeagueId, division);
        var (state, _) = await repository.GetAsync(context.LeagueId, Scope(season), Scope(division));
        if (actor.Coach && state.TeamIds.Count > 0 && !state.TeamIds.Any(id => id.Equals(actor.Team, StringComparison.OrdinalIgnoreCase)))
            throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "This team is not participating in the draft.");
        await Resolve(context.LeagueId, season, division);
        (state, _) = await repository.GetAsync(context.LeagueId, Scope(season), Scope(division));
        var available = await Teams(context.LeagueId, division);
        var players = (await repository.PlayersAsync(context.LeagueId, state.RosterImportId)).OrderBy(x => x.Rank ?? int.MaxValue).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.PlayerId, StringComparer.OrdinalIgnoreCase).ToList();
        var preferences = actor.Coach ? await repository.CoachPreferencesAsync(context.LeagueId, Scope(season), Scope(division), user) : new DraftCoachPreferences([], [], []);
        var remaining = state.Status == "paused" ? (int?)Math.Ceiling((state.RemainingMilliseconds ?? state.TurnSeconds * 1000L) / 1000d) : state.Status == "active" && state.TurnDeadline.HasValue ? Math.Max(0, (int)Math.Ceiling((state.TurnDeadline.Value - Now).TotalSeconds)) : null;
        var current = state.Status == "completed" ? null : Turn(state);
        var next = current is null ? null : Turn(state, current.Overall);
        var nights = await PracticeNights(context.LeagueId, season, division);
        if (actor.Coach) nights = nights.Where(x => x.Key.Equals(actor.Team, StringComparison.OrdinalIgnoreCase)).ToDictionary(x => x.Key, x => x.Value);
        return new(season, division, state.Status, state.TeamIds.Select(id => available.FirstOrDefault(t => t.TeamId.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? new DraftTeam(id, id)).ToList(), available, players, state.Picks, preferences.PlayerIds, state.Rounds, current, next, actor.Team, actor.Admin, state.TurnStartedAt, state.TurnDeadline, remaining, state.TurnSeconds, Now, preferences.Schools, preferences.Positions, state.Rules, GradeCounts(players), GradeCaps(state, players), nights, actor.Admin ? state.Audit : []);
    }

    public async Task<DraftView> ConfigureAsync(string season, string division, DraftSetup request, string user, CorrelationContext context)
    {
        await Admin(user, context.LeagueId);
        var available = await Teams(context.LeagueId, division);
        var ids = request.TeamIds ?? [];
        if (ids.Count < 2 || ids.Any(string.IsNullOrWhiteSpace) || ids.Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != ids.Count || ids.Any(id => !available.Any(t => t.TeamId.Equals(id, StringComparison.OrdinalIgnoreCase))))
            throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Enter at least two distinct participating teams from this division.");
        if (request.Rounds is < 1 or > 20) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Rounds must be between 1 and 20.");
        var rules = request.Rules ?? new();
        ValidateRules(rules);
        await Change(context.LeagueId, season, division, state =>
        {
            if (state.Status != "setup") throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "The draft order is locked after starting.");
            if ((request.Rounds ?? 1) * ids.Count > 150) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "A draft supports at most 150 picks.");
            if (state.Picks.Any(p => !ids.Contains(p.TeamId, StringComparer.OrdinalIgnoreCase) || p.Round > (request.Rounds ?? state.Rounds))) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Existing placements must still have a team and round; undo them before changing setup.");
            state.TeamIds = ids.Select(x => available.First(t => t.TeamId.Equals(x.Trim(), StringComparison.OrdinalIgnoreCase)).TeamId).ToList();
            state.Rounds = request.Rounds ?? state.Rounds; state.Rules = rules;
            Reorder(state);
            state.TurnSeconds = rules.TurnSeconds ?? 120;
        }, async state =>
        {
            if (state.Rules.AutoRounds && state.TeamIds.Count > 0 && state.RosterImportId != "")
            {
                var roster = await repository.PlayersAsync(context.LeagueId, state.RosterImportId);
                state.Rounds = Math.Min(20, Math.Max(1, roster.Count / state.TeamIds.Count));
                if (state.Rounds * state.TeamIds.Count > 150) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "A draft supports at most 150 picks.");
            }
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
                    if (current.Picks.Count > 0) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Cannot replace a roster with existing placements.");
                previous = current.RosterImportId;
                current.RosterImportId = id;
                if (current.Rules.AutoRounds && current.TeamIds.Count > 0) current.Rounds = Math.Min(20, Math.Max(1, players.Count / current.TeamIds.Count));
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
            StartTurn(state, Now);
        }, async state =>
        {
            var players = await repository.PlayersAsync(context.LeagueId, state.RosterImportId);
            if (players.Count < state.TeamIds.Count * state.Rounds) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "The roster must contain enough players for every configured pick.");
            if (state.Rules.GradeBalance && GradeCounts(players).Count > 0 && players.Count == state.TeamIds.Count * state.Rounds)
            {
                var caps = GradeCaps(state, players);
                if (GradeCounts(players).Any(g => g.Value > caps[g.Key] * state.TeamIds.Count)) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Grade balance is infeasible with these teams and rounds.");
            }
        });
        return await GetAsync(season, division, user, context);
    }

    public async Task<DraftView> PickAsync(string season, string division, DraftPickRequest request, string user, CorrelationContext context)
    {
        var actor = await Actor(user, context.LeagueId, division);
        await Resolve(context.LeagueId, season, division);
        await Change(context.LeagueId, season, division, state =>
        {
            var turn = Turn(state);
            if (state.Status != "active" || turn is null) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "The draft is not accepting picks.");
            if (request.ExpectedPick != turn.Overall) throw new ApiGuards.HttpError(409, ErrorCodes.CONCURRENT_MODIFICATION, "The pick has advanced; refresh the board.");
            if (!actor.Coach || !actor.Team.Equals(turn.TeamId, StringComparison.OrdinalIgnoreCase)) throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "It is not your team's turn.");
            var id = (request.PlayerId ?? "").Trim();
            if (id == "" || state.Picks.Any(p => !p.Skipped && string.Equals(p.PlayerId, id, StringComparison.OrdinalIgnoreCase))) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Player is already selected or invalid.");
        }, async state =>
        {
            var id = (request.PlayerId ?? "").Trim();
            var players = await repository.PlayersAsync(context.LeagueId, state.RosterImportId);
            var player = players.FirstOrDefault(p => p.PlayerId.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (player is null) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Player is not in this draft roster.");
            var turn = Turn(state)!;
            var legal = Legality(state, players, turn.TeamId, player);
            if (legal is not null) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, legal);
            AddPick(state, players, turn, player, Now, "manual", null, user);
            Advance(state, Now);
        });
        return await GetAsync(season, division, user, context);
    }

    public async Task<DraftView> PrioritiesAsync(string season, string division, DraftPriorityRequest request, string user, CorrelationContext context)
    {
        var actor = await Actor(user, context.LeagueId, division);
        if (!actor.Coach) throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "Only coaches can save personal priorities.");
        await Resolve(context.LeagueId, season, division);
        var (state, _) = await repository.GetAsync(context.LeagueId, Scope(season), Scope(division));
        if (state.TeamIds.Count > 0 && !state.TeamIds.Any(id => id.Equals(actor.Team, StringComparison.OrdinalIgnoreCase)))
            throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "This team is not participating in the draft.");
        var players = await repository.PlayersAsync(context.LeagueId, state.RosterImportId);
        var current = await repository.CoachPreferencesAsync(context.LeagueId, Scope(season), Scope(division), user);
        var ids = request.PlayerIds ?? current.PlayerIds;
        if (ids.Count > 1000 || ids.Any(string.IsNullOrWhiteSpace) || ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() != ids.Count || ids.Any(id => !players.Any(p => p.PlayerId.Equals(id, StringComparison.OrdinalIgnoreCase))))
            throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Priorities must be distinct players from this roster.");
        var schools = request.Schools is null ? current.Schools : ValidatePreferences(request.Schools, players.Select(p => p.School), "schools");
        var positions = request.Positions is null ? current.Positions : ValidatePreferences(request.Positions, players.Select(p => p.Position), "positions");
        await repository.SaveCoachPreferencesAsync(context.LeagueId, Scope(season), Scope(division), user, new(ids, schools, positions));
        return await GetAsync(season, division, user, context);
    }

    private static List<string> ValidatePreferences(List<string> values, IEnumerable<string?> choices, string label)
    {
        var available = choices.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var trimmed = values.Select(x => x?.Trim() ?? "").ToList();
        if (trimmed.Count > 100 || trimmed.Any(string.IsNullOrWhiteSpace) || trimmed.Distinct(StringComparer.OrdinalIgnoreCase).Count() != trimmed.Count || trimmed.Any(x => !available.Contains(x, StringComparer.OrdinalIgnoreCase)))
            throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, $"Preferred {label} must be distinct values from this roster (max 100).");
        return trimmed.Select(x => available.First(y => y.Equals(x, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    public async Task<DraftView> ControlAsync(string season, string division, DraftControlRequest request, string user, CorrelationContext context)
    {
        await Admin(user, context.LeagueId);
        var action = (request.Action ?? "").Trim().ToLowerInvariant();
        if (action is not ("pause" or "resume" or "skip" or "undo" or "lottery")) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Action must be pause, resume, skip, undo or lottery.");
        if (action == "undo" && string.IsNullOrWhiteSpace(request.Reason)) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Record a reason for undo.");
        if (request.Reason?.Length > 500) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Reason must be at most 500 characters.");
        await Resolve(context.LeagueId, season, division);
        await Change(context.LeagueId, season, division, state =>
        {
            if (action == "lottery")
            {
                if (state.Status != "setup" || state.TeamIds.Count < 2) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Run the lottery during setup after configuring teams.");
                var ids = state.TeamIds.ToArray();
                for (var i = ids.Length - 1; i > 0; i--) { var j = Random.Shared.Next(i + 1); (ids[i], ids[j]) = (ids[j], ids[i]); }
                state.TeamIds = ids.ToList();
                Reorder(state);
                state.Audit.Add(new("lottery", user, "Random draft-order lottery", Now, state.TeamIds.ToList()));
            }
            else if (action == "undo")
            {
                if (state.Picks.Count == 0) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "There is no pick to undo.");
                var last = state.Picks.Last();
                if (last.Source == "sibling") last = state.Picks.First(p => p.PlayerId?.Equals(last.SiblingOf ?? "", StringComparison.OrdinalIgnoreCase) == true);
                if (request.ExpectedPick.HasValue && request.ExpectedPick != last.Overall) throw new ApiGuards.HttpError(409, ErrorCodes.CONCURRENT_MODIFICATION, "The latest pick changed; refresh.");
                if (last.Source == "placement" && state.Status != "setup") throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Commissioner placements cannot be undone during the draft.");
                var linked = state.Picks.Where(p => p.SiblingOf?.Equals(last.PlayerId ?? "", StringComparison.OrdinalIgnoreCase) == true).ToList();
                state.Picks.Remove(last);
                foreach (var p in linked) state.Picks.Remove(p);
                state.Audit.Add(new("undo", user, request.Reason!.Trim(), Now, PlayerId: last.PlayerId));
                if (state.Status == "completed") state.Status = "active";
                if (state.Status == "active") StartTurn(state, Now, last.Round == 1 ? (state.Rules.FirstRoundSeconds ?? state.TurnSeconds) * 1000L : state.TurnSeconds * 1000L);
                else if (state.Status == "paused") { state.RemainingMilliseconds = (last.Round == 1 ? state.Rules.FirstRoundSeconds ?? state.TurnSeconds : state.TurnSeconds) * 1000L; state.TurnDeadline = null; }
            }
            else if (action == "pause")
            {
                if (state.Status != "active") throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Only an active draft can be paused.");
                state.RemainingMilliseconds = state.TurnDeadline.HasValue ? Math.Max(0, (long)(state.TurnDeadline.Value - Now).TotalMilliseconds) : state.TurnSeconds * 1000L;
                state.Status = "paused";
                state.TurnDeadline = null;
            }
            else if (action == "resume")
            {
                if (state.Status != "paused") throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Only a paused draft can be resumed.");
                state.Status = "active";
                StartTurn(state, Now, state.RemainingMilliseconds ?? state.TurnSeconds * 1000L);
            }
            else
            {
                var turn = Turn(state);
                if (state.Status is not ("active" or "paused") || turn is null) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "There is no turn to skip.");
                if (request.ExpectedPick != turn.Overall) throw new ApiGuards.HttpError(409, ErrorCodes.CONCURRENT_MODIFICATION, "The pick has advanced; refresh the board.");
                state.Picks.Add(new(turn.Overall, turn.Round, turn.PickInRound, turn.TeamId, null, Now, true, user, "commissioner-skip"));
                Advance(state, Now);
            }
        });
        return await GetAsync(season, division, user, context);
    }

    public async Task<DraftView> PlaceAsync(string season, string division, DraftPlacementRequest request, string user, CorrelationContext context)
    {
        await Admin(user, context.LeagueId);
        var team = (request.TeamId ?? "").Trim();
        var id = (request.PlayerId ?? "").Trim();
        var reason = (request.Reason ?? "").Trim();
        if (team == "" || id == "" || reason == "") throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Team, player and placement reason are required.");
        if (reason.Length > 500) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Placement reason must be at most 500 characters.");
        var role = (request.Role ?? "head").Trim().ToLowerInvariant();
        if (role is not ("head" or "assistant")) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Placement role must be head or assistant.");
        await Change(context.LeagueId, season, division, state =>
        {
            if (state.Status != "setup" || !state.TeamIds.Contains(team, StringComparer.OrdinalIgnoreCase)) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Place players during setup for a participating team.");
            if (role == "assistant" && !state.Rules.AllowAssistantChild) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Assistant coach placements are disabled.");
        }, async state =>
        {
            var players = await repository.PlayersAsync(context.LeagueId, state.RosterImportId);
            var player = players.FirstOrDefault(p => p.PlayerId.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Player is not in this roster.");
            if (player.CoachChildOfTeam is not null && !player.CoachChildOfTeam.Equals(team, StringComparison.OrdinalIgnoreCase)) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Player is linked to a different coach team.");
            if (state.Picks.Any(p => p.TeamId.Equals(team, StringComparison.OrdinalIgnoreCase) && p.Source == "placement")) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "Only one coach-child placement is allowed per team.");
            var round = request.Round ?? (state.Rules.PlacementByTier && player.Tier is not null && state.Rules.TierRounds?.FirstOrDefault(x => x.Key.Equals(player.Tier, StringComparison.OrdinalIgnoreCase)) is { Key: not null } tierRound ? tierRound.Value : state.Rules.PlacementRound ?? 1);
            if (round < 1 || round > state.Rounds) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Placement round is outside the configured draft.");
            var turn = TurnAt(state, team, round) ?? throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Team does not have a slot in that round.");
            if (state.Picks.Any(p => p.Overall == turn.Overall)) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "This team's placement slot is already used.");
            var legal = Legality(state, players, team, player, true);
            if (legal is not null) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, legal);
            AddPick(state, players, turn, player, Now, "placement", $"{role}: {reason}", user);
            state.Audit.Add(new("placement", user, reason, Now, PlayerId: player.PlayerId));
        });
        return await GetAsync(season, division, user, context);
    }

    public async Task<string> ExportAsync(string season, string division, string teamId, string user, CorrelationContext context)
    {
        var actor = await Actor(user, context.LeagueId, division);
        if (!actor.Admin && !actor.Team.Equals(teamId, StringComparison.OrdinalIgnoreCase)) throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "Coaches can export only their own team's roster.");
        await Resolve(context.LeagueId, season, division);
        var (state, _) = await repository.GetAsync(context.LeagueId, Scope(season), Scope(division));
        if (!state.TeamIds.Any(id => id.Equals(teamId, StringComparison.OrdinalIgnoreCase))) throw new ApiGuards.HttpError(404, ErrorCodes.TEAM_NOT_FOUND, "Team is not participating in this draft.");
        var players = (await repository.PlayersAsync(context.LeagueId, state.RosterImportId)).ToDictionary(p => p.PlayerId, StringComparer.OrdinalIgnoreCase);
        var csv = new StringBuilder("teamId,overall,round,playerId,name,school,position,grade,evaluated,evaluationRank,tier,unavailableNight,source,reason,pickedAt\n");
        foreach (var pick in state.Picks.Where(p => !p.Skipped && p.TeamId.Equals(teamId, StringComparison.OrdinalIgnoreCase) && p.PlayerId is not null).OrderBy(p => p.Overall))
        {
            var player = players.GetValueOrDefault(pick.PlayerId!);
            csv.AppendLine($"{Csv(teamId)},{pick.Overall},{pick.Round},{Csv(pick.PlayerId!)},{Csv(player?.Name ?? "")},{Csv(player?.School ?? "")},{Csv(player?.Position ?? "")},{Csv(player?.Grade ?? "")},{player?.Evaluated},{player?.EvaluationRank},{Csv(player?.Tier ?? "")},{Csv(player?.UnavailableNight ?? "")},{Csv(pick.Source)},{Csv(pick.Reason ?? "")},{Csv(pick.PickedAt.ToString("O"))}");
        }
        return csv.ToString();
    }

    private static string Csv(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

    private static void StartTurn(DraftBoardState state, DateTimeOffset now, long? remaining = null)
    {
        state.TurnStartedAt = now;
        var current = Turn(state);
        var seconds = current?.Round == 1 ? state.Rules.FirstRoundSeconds ?? state.TurnSeconds : state.TurnSeconds;
        state.TurnDeadline = now.AddMilliseconds(remaining ?? seconds * 1000L);
        state.RemainingMilliseconds = null;
    }

    private static void Advance(DraftBoardState state, DateTimeOffset now)
    {
        if (Turn(state) is null)
        {
            state.Status = "completed";
            state.TurnStartedAt = null; state.TurnDeadline = null; state.RemainingMilliseconds = null;
        }
        else if (state.Status == "active") StartTurn(state, now);
        else if (state.Status == "paused") { state.TurnStartedAt = now; state.TurnDeadline = null; state.RemainingMilliseconds = (Turn(state)?.Round == 1 ? state.Rules.FirstRoundSeconds ?? state.TurnSeconds : state.TurnSeconds) * 1000L; }
    }

    private async Task Resolve(string league, string season, string division)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var (state, etag) = await repository.GetAsync(league, Scope(season), Scope(division));
            if (state.Status == "setup" || state.Status == "completed") return;
            if (state.Status == "active" && state.TurnDeadline is null) { StartTurn(state, Now); if (await repository.SaveAsync(league, Scope(season), Scope(division), state, etag)) return; continue; }
            if (state.Status != "active" || state.TurnDeadline is null || state.TurnDeadline > Now) return;
            var changed = false;
            var now = Now;
            while (state.Status == "active" && state.TurnDeadline.HasValue && state.TurnDeadline <= now)
            {
                var turn = Turn(state);
                if (turn is null) break;
                var deadline = state.TurnDeadline.Value;
                var (player, reason) = await AutoPlayer(league, season, division, state, turn.TeamId);
                if (player is null) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "No available player remains for the timed pick.");
                var players = await repository.PlayersAsync(league, state.RosterImportId);
                AddPick(state, players, turn, player, deadline, "timeout", reason, "auto-draft");
                changed = true;
                Advance(state, deadline);
            }
            if (changed && await repository.SaveAsync(league, Scope(season), Scope(division), state, etag)) return;
            if (!changed) return;
        }
        throw new ApiGuards.HttpError(409, ErrorCodes.CONCURRENT_MODIFICATION, "The board changed. Refresh and try again.");
    }

    private async Task<(DraftPlayer? Player, string Reason)> AutoPlayer(string league, string season, string division, DraftBoardState state, string team)
    {
        var players = await repository.PlayersAsync(league, state.RosterImportId);
        var picked = state.Picks.Where(p => p.PlayerId is not null).Select(p => p.PlayerId!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var available = players.Where(p => !picked.Contains(p.PlayerId)).ToList();
        available = available.Where(p => Legality(state, players, team, p) is null && SiblingsLegal(state, players, team, p)).ToList();
        var users = await repository.PriorityUsersAsync(league, Scope(season), Scope(division));
        var preferences = new DraftCoachPreferences([], [], []);
        foreach (var user in users)
        {
            var member = await memberships.GetMembershipAsync(user, league);
            if (member is null || (member.GetString("Role") ?? "") != Constants.Roles.Coach || !(member.GetString("Division") ?? "").Equals(division, StringComparison.OrdinalIgnoreCase) || !(member.GetString("TeamId") ?? "").Equals(team, StringComparison.OrdinalIgnoreCase)) continue;
            var value = await repository.CoachPreferencesAsync(league, Scope(season), Scope(division), user);
            if (value.PlayerIds.Count + value.Schools.Count + value.Positions.Count > 0) { preferences = value; break; }
        }
        var preferred = preferences.PlayerIds.Select(id => available.FirstOrDefault(p => p.PlayerId.Equals(id, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(p => p is not null);
        if (preferred is not null) return (preferred, "coach-priority");
        var ranked = available.OrderBy(p => p.EvaluationRank ?? p.Rank ?? int.MaxValue).ThenBy(p => p.PlayerId, StringComparer.Ordinal);
        bool School(DraftPlayer p) => preferences.Schools.Contains(p.School?.Trim() ?? "", StringComparer.OrdinalIgnoreCase);
        bool Position(DraftPlayer p) => preferences.Positions.Contains(p.Position?.Trim() ?? "", StringComparer.OrdinalIgnoreCase);
        if (preferences.Schools.Count > 0 && preferences.Positions.Count > 0)
        {
            var both = ranked.FirstOrDefault(p => School(p) && Position(p));
            if (both is not null) return (both, "school-position");
        }
        if (preferences.Positions.Count > 0)
        {
            var position = ranked.FirstOrDefault(Position);
            if (position is not null) return (position, "position");
        }
        if (preferences.Schools.Count > 0)
        {
            var school = ranked.FirstOrDefault(School);
            if (school is not null) return (school, "school");
        }
        var fallback = ranked.FirstOrDefault();
        return (fallback, "roster-rank");
    }

    private async Task Change(string league, string season, string division, Action<DraftBoardState> apply, Func<DraftBoardState, Task>? validate = null)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var (state, etag) = await repository.GetAsync(league, Scope(season), Scope(division));
            var deadline = state.Status == "active" ? state.TurnDeadline : null;
            if (deadline.HasValue && deadline <= Now)
            {
                await Resolve(league, season, division);
                continue;
            }
            apply(state);
            if (validate is not null) await validate(state);
            if (deadline.HasValue && deadline <= Now) { await Resolve(league, season, division); continue; }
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

    public static DraftTurn? Turn(DraftBoardState state, int after = 0)
    {
        if (state.TeamIds.Count == 0) return null;
        for (var index = Math.Max(0, after); index < state.TeamIds.Count * state.Rounds; index++)
            if (!state.Picks.Any(p => p.Overall == index + 1)) return TurnAt(state, index);
        return null;
    }

    private static DraftTurn? TurnAt(DraftBoardState state, int index)
    {
        var round = index / state.TeamIds.Count + 1;
        var offset = index % state.TeamIds.Count;
        return new(index + 1, round, offset + 1, state.TeamIds[round % 2 == 1 ? offset : state.TeamIds.Count - 1 - offset]);
    }

    private static DraftTurn? TurnAt(DraftBoardState state, string team, int round)
        => Enumerable.Range((round - 1) * state.TeamIds.Count, state.TeamIds.Count).Select(i => TurnAt(state, i)).FirstOrDefault(t => t?.TeamId.Equals(team, StringComparison.OrdinalIgnoreCase) == true);

    private static void Reorder(DraftBoardState state)
    {
        state.Picks = state.Picks.Select(p =>
        {
            var turn = TurnAt(state, p.TeamId, p.Round);
            return turn is null ? p : p with { Overall = turn.Overall, PickInRound = turn.PickInRound };
        }).ToList();
    }

    private static void ValidateRules(DraftRules rules)
    {
        if (rules.TurnSeconds is null or < 15 or > 900 || rules.FirstRoundSeconds is < 15 or > 900 || rules.PlacementRound is < 1 or > 20 || rules.TierRounds?.Any(x => x.Key.Length > 32 || x.Value < 1 || x.Value > 20) == true || rules.TierCaps?.Any(x => x.Key.Length > 32 || x.Value < 0 || x.Value > 150) == true || rules.TierRounds?.Count > 50 || rules.TierCaps?.Count > 50)
            throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Invalid clock, tier cap or placement round.");
    }

    private static Dictionary<string,int> GradeCounts(List<DraftPlayer> players) => players.Where(p => !string.IsNullOrWhiteSpace(p.Grade)).GroupBy(p => p.Grade!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
    private static Dictionary<string,int> GradeCaps(DraftBoardState state, List<DraftPlayer> players)
    {
        var counts = GradeCounts(players);
        var total = counts.Values.Sum();
        return counts.ToDictionary(x => x.Key, x => total == 0 ? 0 : (int)Math.Ceiling((decimal)x.Value * state.Rounds / total), StringComparer.OrdinalIgnoreCase);
    }

    private static string? Legality(DraftBoardState state, List<DraftPlayer> players, string team, DraftPlayer player, bool placement = false)
    {
        if (state.Picks.Any(p => !p.Skipped && p.PlayerId?.Equals(player.PlayerId, StringComparison.OrdinalIgnoreCase) == true)) return "Player is already selected.";
        var own = state.Picks.Where(p => p.TeamId.Equals(team, StringComparison.OrdinalIgnoreCase) && !p.Skipped && p.PlayerId is not null).Select(p => players.FirstOrDefault(x => x.PlayerId.Equals(p.PlayerId!, StringComparison.OrdinalIgnoreCase))).Where(p => p is not null).ToList();
        if (state.Rules.TierCaps is not null && player.Tier is not null && state.Rules.TierCaps.FirstOrDefault(x => x.Key.Equals(player.Tier, StringComparison.OrdinalIgnoreCase)) is { Key: not null } tierCap && own.Count(p => p!.Tier?.Equals(player.Tier, StringComparison.OrdinalIgnoreCase) == true) >= tierCap.Value) return $"Tier {player.Tier} cap reached for this team.";
        if (state.Rules.GradeBalance && player.Grade is not null && GradeCaps(state, players).TryGetValue(player.Grade, out var gradeCap) && own.Count(p => p!.Grade?.Equals(player.Grade, StringComparison.OrdinalIgnoreCase) == true) >= gradeCap) return $"Grade {player.Grade} maximum ({gradeCap}) reached for this team.";
        if (state.Rules.EvaluationGate && !player.Evaluated && !placement)
        {
            var evaluated = players.Where(p => p.Evaluated && !state.Picks.Any(x => x.PlayerId?.Equals(p.PlayerId, StringComparison.OrdinalIgnoreCase) == true)).ToList();
            if (evaluated.Count > 0 && evaluated.Any(p => Legality(state, players, team, p, true) is null && SiblingsLegal(state, players, team, p))) return "Evaluated players must be selected first; this team still has a legal evaluated player.";
        }
        return null;
    }

    private static bool SiblingsLegal(DraftBoardState state, List<DraftPlayer> players, string team, DraftPlayer player)
    {
        if (string.IsNullOrWhiteSpace(player.SiblingGroup)) return true;
        var siblings = players.Where(p => p.SiblingGroup?.Equals(player.SiblingGroup, StringComparison.OrdinalIgnoreCase) == true && !p.PlayerId.Equals(player.PlayerId, StringComparison.OrdinalIgnoreCase) && !state.Picks.Any(x => x.PlayerId?.Equals(p.PlayerId, StringComparison.OrdinalIgnoreCase) == true)).ToList();
        var turn = Turn(state);
        if (turn is null) return false;
        var slots = Enumerable.Range(turn.Overall, state.TeamIds.Count * state.Rounds - turn.Overall).Select(i => TurnAt(state, i)).Where(t => t?.TeamId.Equals(team, StringComparison.OrdinalIgnoreCase) == true && !state.Picks.Any(p => p.Overall == t.Overall)).ToList();
        if (siblings.Count > slots.Count) return false;
        var clone = new DraftBoardState { TeamIds = state.TeamIds, Rounds = state.Rounds, Rules = state.Rules, Picks = state.Picks.ToList() };
        clone.Picks.Add(new(turn.Overall, turn.Round, turn.PickInRound, team, player.PlayerId, DateTimeOffset.MinValue));
        foreach (var sibling in siblings)
        {
            if (Legality(clone, players, team, sibling, true) is not null) return false;
            clone.Picks.Add(new(slots[clone.Picks.Count - state.Picks.Count - 1]!.Overall, 1, 1, team, sibling.PlayerId, DateTimeOffset.MinValue));
        }
        return true;
    }

    private static void AddPick(DraftBoardState state, List<DraftPlayer> players, DraftTurn turn, DraftPlayer player, DateTimeOffset time, string source, string? reason, string actor)
    {
        var fallback = state.Rules.EvaluationGate && !player.Evaluated && players.Any(p => p.Evaluated && !state.Picks.Any(x => x.PlayerId?.Equals(p.PlayerId, StringComparison.OrdinalIgnoreCase) == true));
        if (fallback && source != "placement") reason = string.IsNullOrWhiteSpace(reason) ? "evaluation-fallback" : $"{reason};evaluation-fallback";
        state.Picks.Add(new(turn.Overall, turn.Round, turn.PickInRound, turn.TeamId, player.PlayerId, time, Actor: actor, Source: source, Reason: reason));
        if (string.IsNullOrWhiteSpace(player.SiblingGroup)) return;
        var siblings = players.Where(p => p.SiblingGroup?.Equals(player.SiblingGroup, StringComparison.OrdinalIgnoreCase) == true && !p.PlayerId.Equals(player.PlayerId, StringComparison.OrdinalIgnoreCase) && !state.Picks.Any(x => x.PlayerId?.Equals(p.PlayerId, StringComparison.OrdinalIgnoreCase) == true)).OrderBy(p => p.PlayerId, StringComparer.Ordinal).ToList();
        foreach (var sibling in siblings)
        {
            var reserved = Enumerable.Range(turn.Overall, state.TeamIds.Count * state.Rounds - turn.Overall).Select(i => TurnAt(state, i)).FirstOrDefault(t => t?.TeamId.Equals(turn.TeamId, StringComparison.OrdinalIgnoreCase) == true && !state.Picks.Any(p => p.Overall == t.Overall));
            if (reserved is null) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "No next team pick remains for a linked sibling.");
            if (Legality(state, players, turn.TeamId, sibling, true) is { } error) throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, $"Sibling placement is not legal: {error}");
            state.Picks.Add(new(reserved.Overall, reserved.Round, reserved.PickInRound, turn.TeamId, sibling.PlayerId, time, Actor: actor, Source: "sibling", Reason: "Linked sibling", SiblingOf: player.PlayerId));
        }
    }

    private async Task<Dictionary<string,string>> PracticeNights(string league, string season, string division)
    {
        if (practice is null) return [];
        var preferences = await practice.ListAsync(league, season);
        var assignments = (await practice.AssignmentsAsync(league, season)).Items;
        var result = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in preferences.Where(x => x.Division.Equals(division, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(x.TeamId)))
        {
            var assigned = assignments.FirstOrDefault(a => a.TeamId.Equals(p.TeamId, StringComparison.OrdinalIgnoreCase) && a.Division.Equals(division, StringComparison.OrdinalIgnoreCase));
            var id = assigned?.OptionId ?? p.OptionIds.FirstOrDefault();
            if (id is null) continue;
            var pieces = id.Split('|');
            var night = pieces.Length >= 3 && DateOnly.TryParseExact(pieces[^2], "yyyy-MM-dd", out var date) ? date.DayOfWeek.ToString()[..3] : null;
            if (night is not null) result[p.TeamId] = night;
        }
        foreach (var assignment in assignments.Where(a => a.Division.Equals(division, StringComparison.OrdinalIgnoreCase) && !result.ContainsKey(a.TeamId)))
        {
            var pieces = assignment.OptionId.Split('|');
            if (pieces.Length >= 3 && DateOnly.TryParseExact(pieces[^2], "yyyy-MM-dd", out var date)) result[assignment.TeamId] = date.DayOfWeek.ToString()[..3];
        }
        return result;
    }

    public static DraftImportResult Parse(List<string[]> rows)
    {
        var errors = new List<ImportRowError>();
        if (rows.Count < 2) return new(0, [new(1, "Provide a header and at least one player.")]);
        var headers = CsvMini.HeaderIndex(rows[0]);
        if (!headers.ContainsKey("playerid") || !headers.ContainsKey("name")) return new(0, [new(1, "Required columns: playerId,name. Optional: rank,school,position,grade,evaluated,evaluationRank,tier,unavailableNight,siblingGroup,coachChildOfTeam.")]);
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
            if (CsvMini.Get(row, headers, "school").Trim().Length > 100 || CsvMini.Get(row, headers, "position").Trim().Length > 100) errors.Add(new(i + 1, "School and position must each be at most 100 characters."));
            if (id != "" && !seen.Add(id)) errors.Add(new(i + 1, $"Duplicate playerId: {id}."));
            if (rank != "" && (!int.TryParse(rank, out var value) || value < 1 || value > 1000)) errors.Add(new(i + 1, "Rank must be a number from 1 to 1000."));
            var grade = CsvMini.Get(row, headers, "grade").Trim();
            if (grade != "" && Grade(grade) is null) errors.Add(new(i + 1, "Grade must be 4 or 5 (4th/5th are also accepted)."));
            var evaluated = CsvMini.Get(row, headers, "evaluated").Trim().ToLowerInvariant();
            if (evaluated != "" && evaluated is not ("true" or "false" or "yes" or "no" or "1" or "0")) errors.Add(new(i + 1, "Evaluated must be true or false."));
            var evaluation = CsvMini.Get(row, headers, "evaluationRank").Trim();
            if (evaluation != "" && (!int.TryParse(evaluation, out var ev) || ev < 1 || ev > 1000)) errors.Add(new(i + 1, "Evaluation rank must be a number from 1 to 1000."));
            if (CsvMini.Get(row, headers, "tier").Trim().Length > 32 || Sibling(row, headers)?.Length > 64 || CsvMini.Get(row, headers, "coachChildOfTeam").Trim().Length > 64) errors.Add(new(i + 1, "Tier max 32; sibling group and coach team max 64."));
            var night = CsvMini.Get(row, headers, "unavailableNight").Trim();
            if (night != "" && Night(night) is null) errors.Add(new(i + 1, "Unavailable night must be one weekday (Mon–Sun)."));
            count++;
        }
        if (count == 0) errors.Add(new(1, "No players found."));
        return new(errors.Count == 0 ? count : 0, errors);
    }

    private static List<DraftPlayer> BuildPlayers(List<string[]> rows)
    {
        var headers = CsvMini.HeaderIndex(rows[0]);
        return rows.Skip(1).Where(r => !CsvMini.IsBlankRow(r)).Select(r => new DraftPlayer(CsvMini.Get(r, headers, "playerId").Trim(), CsvMini.Get(r, headers, "name").Trim(),
            int.TryParse(CsvMini.Get(r, headers, "rank"), out var rank) ? rank : null, Optional(CsvMini.Get(r, headers, "school")), Optional(CsvMini.Get(r, headers, "position")), Grade(CsvMini.Get(r, headers, "grade")), CsvMini.Get(r, headers, "evaluated").Trim().ToLowerInvariant() is "true" or "yes" or "1" || int.TryParse(CsvMini.Get(r, headers, "evaluationRank"), out _), int.TryParse(CsvMini.Get(r, headers, "evaluationRank"), out var ev) ? ev : null, Optional(CsvMini.Get(r, headers, "tier")), Night(CsvMini.Get(r, headers, "unavailableNight")), Sibling(r, headers), Optional(CsvMini.Get(r, headers, "coachChildOfTeam")))).ToList();
    }

    private static string? Optional(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static string? Grade(string value) => value.Trim().ToLowerInvariant() switch { "4" or "4th" or "grade 4" => "4", "5" or "5th" or "grade 5" => "5", "" => null, _ => null };
    private static string? Night(string value) => value.Trim().ToLowerInvariant() switch { "mon" or "monday" => "Mon", "tue" or "tuesday" => "Tue", "wed" or "wednesday" => "Wed", "thu" or "thursday" => "Thu", "fri" or "friday" => "Fri", "sat" or "saturday" => "Sat", "sun" or "sunday" => "Sun", _ => null };
    private static string? Sibling(string[] row, Dictionary<string,int> headers) => Optional(CsvMini.Get(row, headers, "siblingGroup")) ?? Optional(CsvMini.Get(row, headers, "siblingOf"));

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
