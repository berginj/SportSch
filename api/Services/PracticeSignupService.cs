using GameSwap.Functions.Models;
using GameSwap.Functions.Repositories;
using GameSwap.Functions.Storage;

namespace GameSwap.Functions.Services;

public interface IPracticeSignupService
{
    Task<PracticePreferenceView> GetAsync(string? season, string user, CorrelationContext context, string? division = null);
    Task<PracticePreferenceView> SaveAsync(string season, PracticePreferenceSave request, string user, CorrelationContext context);
    Task<PracticePreferenceView> AssignAsync(string season, PracticeAssignmentRequest request, string user, CorrelationContext context);
}

public sealed class PracticeSignupService(IPracticeSignupRepository repository, IFieldInventoryImportRepository inventory, IMembershipRepository memberships, ITeamRepository teams, IDivisionRepository divisions, IFieldRepository fields) : IPracticeSignupService
{
    public async Task<PracticePreferenceView> GetAsync(string? season, string user, CorrelationContext context, string? division = null)
    {
        var actor = await Actor(user, context.LeagueId);
        var commits = (await inventory.GetCommitRunsAsync(context.LeagueId)).Where(x => !x.DryRun && !string.IsNullOrWhiteSpace(x.SeasonLabel)).ToList();
        var allocations = await repository.AllocationsAsync(context.LeagueId);
        var allocationSeasons = allocations.SelectMany(a => AllocationSeasons(a)).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        var seasons = allocationSeasons.Concat(commits.Select(x => x.SeasonLabel).Where(x => !allocationSeasons.Contains(x, StringComparer.OrdinalIgnoreCase))).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        var selected = string.IsNullOrWhiteSpace(season) ? seasons.FirstOrDefault() ?? "" : season.Trim();
        var divisionOptions = allocations.Select(a => a.Division).Concat((await divisions.QueryDivisionsAsync(context.LeagueId)).Select(d => d.GetString("Code") ?? d.RowKey)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        var scope = actor.Admin ? (division ?? "") : actor.Division;
        if (actor.Admin && scope == "" && allocations.Count > 0) scope = allocations.Select(a => a.Division).OrderBy(x => x).First();
        var predicted = allocations.Any(a => AllocationSeasons(a).Contains(selected, StringComparer.OrdinalIgnoreCase) && (scope == "" || a.Division.Equals(scope, StringComparison.OrdinalIgnoreCase)));
        var records = selected == "" || predicted ? [] : await inventory.GetLiveRecordsAsync(context.LeagueId, selected);
        var aliases = await inventory.GetDivisionAliasesAsync(context.LeagueId);
        var canonicalDivisions = await divisions.QueryDivisionsAsync(context.LeagueId);
        var options = predicted ? await PredictedOptions(allocations, selected, scope, context.LeagueId) : records.Where(x => x.AvailabilityStatus == FieldInventoryAvailabilityStatuses.Available &&
                x.UtilizationStatus == FieldInventoryUtilizationStatuses.NotUsed && !string.IsNullOrWhiteSpace(x.FieldId))
            .SelectMany(x => Expand(x, scope, aliases, canonicalDivisions)).GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderBy(x => x.Date).ThenBy(x => x.StartTime).ThenBy(x => x.FieldName).ToList();
        var preferences = selected == "" ? [] : await repository.ListAsync(context.LeagueId, selected);
        if (scope != "") preferences = preferences.Where(p => p.Division.Equals(scope, StringComparison.OrdinalIgnoreCase)).ToList();
        var own = actor.Admin ? null : preferences.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.CoachUserId) && x.CoachUserId.Equals(user, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(actor.Team) && x.TeamId.Equals(actor.Team, StringComparison.OrdinalIgnoreCase))
            ?? (actor.Team == "" ? preferences.FirstOrDefault(x => x.CoachUserId?.Equals(user, StringComparison.OrdinalIgnoreCase) == true && x.TeamId == "") : preferences.FirstOrDefault(x => x.TeamId.Equals(actor.Team, StringComparison.OrdinalIgnoreCase)));
        var source = predicted ? "League field availability allocations" : records.Select(x => x.SourceWorkbookUrl).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
        var asOf = commits.Where(x => x.SeasonLabel.Equals(selected, StringComparison.OrdinalIgnoreCase)).Select(x => (DateTimeOffset?)x.CreatedAt).OrderByDescending(x => x).FirstOrDefault();
        var assignments = selected == "" ? [] : (await repository.AssignmentsAsync(context.LeagueId, selected)).Items;
        var conflicts = preferences.SelectMany(p => p.OptionIds.Select(id => (id, team: Target(p))))
            .GroupBy(x => x.id, StringComparer.OrdinalIgnoreCase).Where(g => g.Select(x => x.team).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            .Select(g => new PracticeConflict(g.Key, g.Select(x => x.team).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList())).ToList();
        foreach (var option in options)
        {
            if (conflicts.Any(c => c.OptionId.Equals(option.Id, StringComparison.OrdinalIgnoreCase))) continue;
            var overlapping = options.Where(other => !other.Id.Equals(option.Id, StringComparison.OrdinalIgnoreCase) && Overlaps(option, other)).ToList();
            var teamsInConflict = preferences.Where(p => p.OptionIds.Any(id => id.Equals(option.Id, StringComparison.OrdinalIgnoreCase))).Select(Target).ToList();
            foreach (var other in overlapping) teamsInConflict.AddRange(preferences.Where(p => p.OptionIds.Any(id => id.Equals(other.Id, StringComparison.OrdinalIgnoreCase))).Select(Target));
            if (teamsInConflict.Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
                conflicts.Add(new(option.Id, teamsInConflict.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList()));
        }
        return new(selected, seasons, scope, actor.Team, source, asOf, options, own?.OptionIds ?? [], actor.Admin ? preferences.OrderBy(x => x.Division).ThenBy(x => x.TeamName).ToList() : [], actor.Admin ? conflicts : [], actor.Admin ? assignments : assignments.Where(a => a.TeamId.Equals(actor.Team, StringComparison.OrdinalIgnoreCase) && a.Division.Equals(actor.Division, StringComparison.OrdinalIgnoreCase)).ToList(), predicted, divisionOptions);
    }

    public async Task<PracticePreferenceView> SaveAsync(string season, PracticePreferenceSave request, string user, CorrelationContext context)
    {
        var actor = await Actor(user, context.LeagueId);
        if (actor.Admin) throw new ApiGuards.HttpError(403, ErrorCodes.FORBIDDEN, "Only a coach may save preferences.");
        var ids = request.OptionIds ?? [];
        if (ids.Count is < 2 or > 3 || ids.Any(string.IsNullOrWhiteSpace) || ids.Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != ids.Count)
            throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Select exactly 2–3 distinct options in priority order.");
        var view = await GetAsync(season, user, context);
        if (view.SeasonLabel == "") throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Select a season with predicted or historical availability.");
        if (ids.Any(id => !view.Options.Any(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase))))
            throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "One or more options are not available for this division and season.");
        var team = actor.Team == "" ? null : await teams.GetTeamAsync(context.LeagueId, actor.Division, actor.Team);
        var member = await memberships.GetMembershipAsync(user, context.LeagueId);
        var name = member?.GetString("Email") ?? user;
        var prior = (await repository.ListAsync(context.LeagueId, view.SeasonLabel)).FirstOrDefault(x => x.CoachUserId?.Equals(user, StringComparison.OrdinalIgnoreCase) == true && x.TeamId == "" && x.Division.Equals(actor.Division, StringComparison.OrdinalIgnoreCase));
        await repository.SaveAsync(context.LeagueId, view.SeasonLabel, new(actor.Team, team?.GetString("Name") ?? actor.Team, actor.Division, ids.Select(x => x.Trim()).ToList(), DateTimeOffset.UtcNow, user, name));
        if (prior != null && actor.Team != "") await repository.DeleteAsync(context.LeagueId, view.SeasonLabel, prior);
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
        var options = (await GetAsync(season, user, context, division)).Options;
        var option = options.FirstOrDefault(x => x.Id.Equals(optionId, StringComparison.OrdinalIgnoreCase));
        if (!request.Remove && option is null) throw new ApiGuards.HttpError(400, ErrorCodes.BAD_REQUEST, "Option is not available.");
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
                if (assignments.Any(a => !a.TeamId.Equals(teamId, StringComparison.OrdinalIgnoreCase) && options.Any(o => o.Id.Equals(a.OptionId, StringComparison.OrdinalIgnoreCase) && Overlaps(o, option!))))
                    throw new ApiGuards.HttpError(409, ErrorCodes.CONFLICT, "An overlapping historical option is already assigned to another team.");
                if (assignments.Any(a => a.TeamId.Equals(teamId, StringComparison.OrdinalIgnoreCase) && a.Division.Equals(division, StringComparison.OrdinalIgnoreCase) && a.OptionId.Equals(optionId, StringComparison.OrdinalIgnoreCase)))
                    return await GetAsync(season, user, context, division);
                assignments.Add(new(option!.Id, teamId, division, user, DateTimeOffset.UtcNow));
            }
            if (await repository.SaveAssignmentsAsync(context.LeagueId, season, assignments, etag)) return await GetAsync(season, user, context, division);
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
        if (string.IsNullOrWhiteSpace(division)) throw new ApiGuards.HttpError(403, ErrorCodes.COACH_TEAM_REQUIRED, "Ask your commissioner to assign you a division before signing up.");
        return (division, team, false);
    }

    private static string Target(PracticePreference p) => $"{p.Division}|{(string.IsNullOrWhiteSpace(p.TeamId) ? (p.CoachName ?? p.CoachUserId ?? "Coach") : p.TeamId)}";
    private static bool Overlaps(PracticePreferenceOption a, PracticePreferenceOption b)
    {
        if (!a.FieldId.Equals(b.FieldId, StringComparison.OrdinalIgnoreCase) || !TimeUtil.Overlaps(Minutes(a.StartTime), Minutes(a.EndTime), Minutes(b.StartTime), Minutes(b.EndTime))) return false;
        if (a.RecursWeekly && b.RecursWeekly)
            return DateOnly.Parse(a.Date).DayOfWeek == DateOnly.Parse(b.Date).DayOfWeek && string.CompareOrdinal(a.Date, b.EndsOn ?? b.Date) <= 0 && string.CompareOrdinal(b.Date, a.EndsOn ?? a.Date) <= 0;
        return a.Date == b.Date;
    }

    private static IEnumerable<string> AllocationSeasons(PredictedPracticeAllocation a)
    {
        if (!DateOnly.TryParseExact(a.StartsOn, "yyyy-MM-dd", out var date)) return [];
        var season = date.Month is >= 3 and <= 6 ? "Spring" : date.Month is >= 7 and <= 8 ? "Summer" : date.Month is >= 9 and <= 11 ? "Fall" : "Winter";
        return [$"{season} {date.Year}"];
    }

    private async Task<List<PracticePreferenceOption>> PredictedOptions(List<PredictedPracticeAllocation> allocations, string season, string division, string league)
    {
        var result = new List<PracticePreferenceOption>();
        foreach (var allocation in allocations.Where(a => AllocationSeasons(a).Contains(season, StringComparer.OrdinalIgnoreCase) && (division == "" || a.Division.Equals(division, StringComparison.OrdinalIgnoreCase))))
        {
            if (string.IsNullOrWhiteSpace(allocation.FieldKey) || !DateOnly.TryParseExact(allocation.StartsOn, "yyyy-MM-dd", out var start) || !DateOnly.TryParseExact(allocation.EndsOn, "yyyy-MM-dd", out var end) || end < start ||
                !TimeUtil.TryParseMinutes(allocation.StartTime, out var first) || !TimeUtil.TryParseMinutes(allocation.EndTime, out var last) || last <= first) continue;
            var days = allocation.DaysOfWeek.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => x.Trim().ToLowerInvariant()).Select(x => x.StartsWith("sun") ? DayOfWeek.Sunday : x.StartsWith("mon") ? DayOfWeek.Monday : x.StartsWith("tue") ? DayOfWeek.Tuesday : x.StartsWith("wed") ? DayOfWeek.Wednesday : x.StartsWith("thu") ? DayOfWeek.Thursday : x.StartsWith("fri") ? DayOfWeek.Friday : x.StartsWith("sat") ? DayOfWeek.Saturday : (DayOfWeek?)null).Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToList();
            var field = await fields.GetFieldByKeyAsync(league, allocation.FieldKey);
            var fieldName = field?.GetString("DisplayName") ?? field?.GetString("FieldName") ?? allocation.FieldKey;
            for (var date = start; date <= end; date = date.AddDays(1))
            {
                if (days.Count > 0 && !days.Contains(date.DayOfWeek)) continue;
                for (var pos = first; pos + 90 <= last; pos += 90)
                {
                    var id = $"predicted|{allocation.FieldKey.ToLowerInvariant()}|{date:yyyy-MM-dd}|{pos}";
                    if (result.Any(x => x.FieldId.Equals(allocation.FieldKey, StringComparison.OrdinalIgnoreCase) && x.Division.Equals(allocation.Division, StringComparison.OrdinalIgnoreCase) && DateOnly.Parse(x.Date).DayOfWeek == date.DayOfWeek && x.StartTime == Format(pos))) continue;
                    result.Add(new(id, allocation.FieldKey, fieldName, date.ToString("yyyy-MM-dd"), Format(pos), Format(pos + 90), allocation.Division, end.ToString("yyyy-MM-dd"), true, start.ToString("yyyy-MM-dd")));
                }
                if (days.Count == 0 || days.All(d => result.Any(x => x.FieldId.Equals(allocation.FieldKey, StringComparison.OrdinalIgnoreCase) && x.Division.Equals(allocation.Division, StringComparison.OrdinalIgnoreCase) && DateOnly.Parse(x.Date).DayOfWeek == d && x.StartTime == Format(first)))) break;
            }
        }
        return result.GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderBy(x => x.Date).ThenBy(x => x.StartTime).ThenBy(x => x.FieldName).ToList();
    }

    private static string Format(int minutes) => TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(minutes)).ToString("HH:mm");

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
