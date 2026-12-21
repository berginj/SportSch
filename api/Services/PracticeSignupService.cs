using GameSwap.Functions.Models;
using GameSwap.Functions.Repositories;
using GameSwap.Functions.Storage;

namespace GameSwap.Functions.Services;

public interface IPracticeSignupService
{
    Task<PracticePreferenceView> GetAsync(string? season, string user, CorrelationContext context);
    Task<PracticePreferenceView> SaveAsync(string season, PracticePreferenceSave request, string user, CorrelationContext context);
    Task<PracticePreferenceView> AssignAsync(string season, PracticeAssignmentRequest request, string user, CorrelationContext context);
}

public sealed class PracticeSignupService(IPracticeSignupRepository repository, IFieldInventoryImportRepository inventory, IMembershipRepository memberships, ITeamRepository teams, IDivisionRepository divisions) : IPracticeSignupService
{
    public async Task<PracticePreferenceView> GetAsync(string? season, string user, CorrelationContext context)
    {
        var actor = await Actor(user, context.LeagueId);
        var commits = (await inventory.GetCommitRunsAsync(context.LeagueId)).Where(x => !x.DryRun && !string.IsNullOrWhiteSpace(x.SeasonLabel)).ToList();
        var seasons = commits.Select(x => x.SeasonLabel).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        var selected = string.IsNullOrWhiteSpace(season) ? seasons.FirstOrDefault() ?? "" : season.Trim();
        var records = selected == "" ? [] : await inventory.GetLiveRecordsAsync(context.LeagueId, selected);
        var aliases = await inventory.GetDivisionAliasesAsync(context.LeagueId);
        var canonicalDivisions = await divisions.QueryDivisionsAsync(context.LeagueId);
        var options = records.Where(x => x.AvailabilityStatus == FieldInventoryAvailabilityStatuses.Available &&
                x.UtilizationStatus == FieldInventoryUtilizationStatuses.NotUsed && !string.IsNullOrWhiteSpace(x.FieldId))
            .SelectMany(x => Expand(x, actor.Division, aliases, canonicalDivisions)).GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderBy(x => x.Date).ThenBy(x => x.StartTime).ThenBy(x => x.FieldName).ToList();
        var preferences = selected == "" ? [] : await repository.ListAsync(context.LeagueId, selected);
        var own = preferences.FirstOrDefault(x => x.TeamId.Equals(actor.Team, StringComparison.OrdinalIgnoreCase) && x.Division.Equals(actor.Division, StringComparison.OrdinalIgnoreCase));
        var source = records.Select(x => x.SourceWorkbookUrl).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
        var asOf = commits.Where(x => x.SeasonLabel.Equals(selected, StringComparison.OrdinalIgnoreCase)).Select(x => (DateTimeOffset?)x.CreatedAt).OrderByDescending(x => x).FirstOrDefault();
        var assignments = selected == "" ? [] : (await repository.AssignmentsAsync(context.LeagueId, selected)).Items;
        var conflicts = preferences.SelectMany(p => p.OptionIds.Select(id => (id, team: $"{p.Division}|{p.TeamId}")))
            .GroupBy(x => x.id, StringComparer.OrdinalIgnoreCase).Where(g => g.Select(x => x.team).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            .Select(g => new PracticeConflict(g.Key, g.Select(x => x.team).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList())).ToList();
        foreach (var option in options)
        {
            if (conflicts.Any(c => c.OptionId.Equals(option.Id, StringComparison.OrdinalIgnoreCase))) continue;
            var overlapping = options.Where(other => !other.Id.Equals(option.Id, StringComparison.OrdinalIgnoreCase) && other.FieldId.Equals(option.FieldId, StringComparison.OrdinalIgnoreCase) && other.Date == option.Date && TimeUtil.Overlaps(Minutes(option.StartTime), Minutes(option.EndTime), Minutes(other.StartTime), Minutes(other.EndTime))).ToList();
            var teamsInConflict = preferences.Where(p => p.OptionIds.Any(id => id.Equals(option.Id, StringComparison.OrdinalIgnoreCase))).Select(p => $"{p.Division}|{p.TeamId}").ToList();
            foreach (var other in overlapping) teamsInConflict.AddRange(preferences.Where(p => p.OptionIds.Any(id => id.Equals(other.Id, StringComparison.OrdinalIgnoreCase))).Select(p => $"{p.Division}|{p.TeamId}"));
            if (teamsInConflict.Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
                conflicts.Add(new(option.Id, teamsInConflict.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList()));
        }
        return new(selected, seasons, actor.Division, actor.Team, source, asOf, options, own?.OptionIds ?? [], actor.Admin ? preferences.OrderBy(x => x.Division).ThenBy(x => x.TeamName).ToList() : [], actor.Admin ? conflicts : [], actor.Admin ? assignments : assignments.Where(a => a.TeamId.Equals(actor.Team, StringComparison.OrdinalIgnoreCase) && a.Division.Equals(actor.Division, StringComparison.OrdinalIgnoreCase)).ToList());
    }

    public async Task<PracticePreferenceView> SaveAsync(string season, PracticePreferenceSave request, string user, CorrelationContext context)
    {
        var actor = await Actor(user, context.LeagueId);
        if (actor.Admin && string.IsNullOrWhiteSpace(actor.Team)) throw new ApiGuards.HttpError(403, ErrorCodes.COACH_TEAM_REQUIRED, "Only a coach assigned to a team can save preferences.");
        if (actor.Admin) throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "Only a coach may save team preferences.");
        var ids = request.OptionIds ?? [];
        if (ids.Count is < 2 or > 3 || ids.Any(string.IsNullOrWhiteSpace) || ids.Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != ids.Count)
            throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Select exactly 2–3 distinct options in priority order.");
        var view = await GetAsync(season, user, context);
        if (view.SeasonLabel == "") throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Select an imported historical season.");
        if (ids.Any(id => !view.Options.Any(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase))))
            throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "One or more options are not historically available for this division and season.");
        var team = await teams.GetTeamAsync(context.LeagueId, actor.Division, actor.Team);
        await repository.SaveAsync(context.LeagueId, view.SeasonLabel, new(actor.Team, team?.GetString("Name") ?? actor.Team, actor.Division, ids.Select(x => x.Trim()).ToList(), DateTimeOffset.UtcNow));
        return await GetAsync(view.SeasonLabel, user, context);
    }

    public async Task<PracticePreferenceView> AssignAsync(string season, PracticeAssignmentRequest request, string user, CorrelationContext context)
    {
        if (!(await Actor(user, context.LeagueId)).Admin) throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "Commissioner access required.");
        var teamId = (request.TeamId ?? "").Trim();
        var division = (request.Division ?? "").Trim();
        var optionId = (request.OptionId ?? "").Trim();
        if (string.IsNullOrWhiteSpace(season) || teamId == "" || division == "" || optionId == "") throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Season, division, team and option are required.");
        var team = await teams.GetTeamAsync(context.LeagueId, division, teamId);
        if (team is null) throw new ApiGuards.HttpError(404, ErrorCodes.TEAM_NOT_FOUND, "Team not found.");
        var options = (await GetAsync(season, user, context)).Options;
        var option = options.FirstOrDefault(x => x.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
        if (!request.Remove && option is null) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Option is not historically available.");
        var preference = (await repository.ListAsync(context.LeagueId, season)).FirstOrDefault(p => p.TeamId.Equals(teamId, StringComparison.OrdinalIgnoreCase) && p.Division.Equals(division, StringComparison.OrdinalIgnoreCase));
        if (!request.Remove && (preference is null || !preference.OptionIds.Any(id => id.Equals(optionId, StringComparison.OrdinalIgnoreCase))))
            throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Assign only an option ranked by this team.");
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var (assignments, etag) = await repository.AssignmentsAsync(context.LeagueId, season);
            if (request.Remove)
            {
                if (!assignments.Any(a => a.OptionId.Equals(optionId, StringComparison.OrdinalIgnoreCase) && a.TeamId.Equals(teamId, StringComparison.OrdinalIgnoreCase) && a.Division.Equals(division, StringComparison.OrdinalIgnoreCase)))
                    throw new ApiGuards.HttpError(404, ErrorCodes.NOT_FOUND, "Assignment not found.");
                assignments.RemoveAll(a => a.OptionId.Equals(optionId, StringComparison.OrdinalIgnoreCase) && a.TeamId.Equals(teamId, StringComparison.OrdinalIgnoreCase) && a.Division.Equals(division, StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                if (assignments.Any(a => a.OptionId.Equals(optionId, StringComparison.OrdinalIgnoreCase) && !a.TeamId.Equals(teamId, StringComparison.OrdinalIgnoreCase)))
                    throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "This historical option is already assigned to another team.");
                if (assignments.Any(a => !a.TeamId.Equals(teamId, StringComparison.OrdinalIgnoreCase) && options.Any(o => o.Id.Equals(a.OptionId, StringComparison.OrdinalIgnoreCase) && o.FieldId.Equals(option!.FieldId, StringComparison.OrdinalIgnoreCase) && o.Date == option.Date && TimeUtil.Overlaps(Minutes(o.StartTime), Minutes(o.EndTime), Minutes(option.StartTime), Minutes(option.EndTime)))))
                    throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "An overlapping historical option is already assigned to another team.");
                if (assignments.Any(a => a.TeamId.Equals(teamId, StringComparison.OrdinalIgnoreCase) && a.Division.Equals(division, StringComparison.OrdinalIgnoreCase) && a.OptionId.Equals(optionId, StringComparison.OrdinalIgnoreCase)))
                    return await GetAsync(season, user, context);
                assignments.Add(new(option!.Id, teamId, division, user, DateTimeOffset.UtcNow));
            }
            if (await repository.SaveAssignmentsAsync(context.LeagueId, season, assignments, etag)) return await GetAsync(season, user, context);
        }
        throw new ApiGuards.HttpError(409, ErrorCodes.CONCURRENT_MODIFICATION, "Assignments changed. Refresh and try again.");
    }

    private async Task<(string Division, string Team, bool Admin)> Actor(string user, string league)
    {
        if (string.IsNullOrWhiteSpace(user) || user == "UNKNOWN") throw new ApiGuards.HttpError(401, ErrorCodes.UNAUTHENTICATED, "Not authenticated.");
        var member = await memberships.GetMembershipAsync(user, league);
        var admin = await memberships.IsGlobalAdminAsync(user) || (member?.GetString("Role") ?? "") == Constants.Roles.LeagueAdmin;
        if (admin) return ("", "", true);
        if ((member?.GetString("Role") ?? "") != Constants.Roles.Coach) throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "Coach access required.");
        var division = member!.GetString("Division") ?? "";
        var team = member.GetString("TeamId") ?? "";
        if (string.IsNullOrWhiteSpace(division) || string.IsNullOrWhiteSpace(team)) throw new ApiGuards.HttpError(403, ErrorCodes.COACH_TEAM_REQUIRED, "Assign this coach a division and team before signing up.");
        return (division, team, false);
    }

    private static List<PracticePreferenceOption> Expand(FieldInventoryLiveRecordEntity row, string division, List<FieldInventoryDivisionAliasEntity> aliases, List<Azure.Data.Tables.TableEntity> canonicalDivisions)
    {
        var rawDivision = (row.AssignedDivision ?? "").Trim();
        var canonical = aliases.FirstOrDefault(x => x.RawDivisionName.Equals(rawDivision, StringComparison.OrdinalIgnoreCase))?.CanonicalDivisionCode
            ?? canonicalDivisions.FirstOrDefault(d => (d.GetString("Name") ?? "").Equals(rawDivision, StringComparison.OrdinalIgnoreCase) || d.RowKey.Equals(rawDivision, StringComparison.OrdinalIgnoreCase))?.RowKey
            ?? rawDivision;
        if (division != "" && canonical != "" && !canonical.Equals(division, StringComparison.OrdinalIgnoreCase) &&
            !canonical.Replace(" ", "").Equals(division.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)) return [];
        if (!TimeUtil.TryParseMinutes(row.StartTime, out var start) || !TimeUtil.TryParseMinutes(row.EndTime, out var end) || end <= start) return [];
        var options = new List<PracticePreferenceOption>();
        for (var pos = start; pos + 90 <= end; pos += 90)
        {
            var id = $"{row.FieldId.ToLowerInvariant()}|{row.Date}|{pos}";
            options.Add(new(id, row.FieldId, string.IsNullOrWhiteSpace(row.FieldName) ? row.RawFieldName : row.FieldName, row.Date,
                TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(pos)).ToString("HH:mm"), TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(pos + 90)).ToString("HH:mm"), canonical));
        }
        return options;
    }

    private static int Minutes(string time) => TimeUtil.TryParseMinutes(time, out var result) ? result : -1;
}
