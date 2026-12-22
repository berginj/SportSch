using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Azure.Data.Tables;
using GameSwap.Functions.Models;
using GameSwap.Functions.Repositories;
using GameSwap.Functions.Services;
using GameSwap.Functions.Storage;
using Moq;
using Xunit;

namespace GameSwap.Tests.Services;

public class PracticeSignupDraftTests
{
    private readonly Mock<IMembershipRepository> memberships = new();
    private readonly Mock<ITeamRepository> teams = new();
    private readonly Mock<IFieldInventoryImportRepository> inventory = new();
    private readonly Mock<IDivisionRepository> divisions = new();
    private readonly Mock<IFieldRepository> fields = new();
    private readonly MemoryDraft draft = new();
    private readonly MemoryPreferences preferences = new();
    private readonly CorrelationContext context = CorrelationContext.Create("admin", "league");

    public PracticeSignupDraftTests()
    {
        memberships.Setup(x => x.GetMembershipAsync("admin", "league")).ReturnsAsync(Member("LeagueAdmin", "", ""));
        memberships.Setup(x => x.GetMembershipAsync("a", "league")).ReturnsAsync(Member("Coach", "D", "A"));
        memberships.Setup(x => x.GetMembershipAsync("b", "league")).ReturnsAsync(Member("Coach", "D", "B"));
        memberships.Setup(x => x.GetMembershipAsync("c", "league")).ReturnsAsync(Member("Coach", "D", "C"));
        memberships.Setup(x => x.GetMembershipAsync("other", "league")).ReturnsAsync(Member("Coach", "OTHER", "A"));
        teams.Setup(x => x.QueryTeamsByDivisionAsync("league", "D")).ReturnsAsync(new List<TableEntity> { Team("A"), Team("B"), Team("C") });
        teams.Setup(x => x.GetTeamAsync("league", "D", "A")).ReturnsAsync(Team("A"));
        teams.Setup(x => x.GetTeamAsync("league", "D", "B")).ReturnsAsync(Team("B"));
        inventory.Setup(x => x.GetCommitRunsAsync("league")).ReturnsAsync(new List<FieldInventoryCommitRunEntity> { new() { SeasonLabel = "Spring 2026", CreatedAt = DateTimeOffset.UtcNow } });
        inventory.Setup(x => x.GetDivisionAliasesAsync("league")).ReturnsAsync(new List<FieldInventoryDivisionAliasEntity>());
        divisions.Setup(x => x.QueryDivisionsAsync("league")).ReturnsAsync(new List<TableEntity>());
        fields.Setup(x => x.GetFieldByKeyAsync("league", It.IsAny<string>())).ReturnsAsync((TableEntity?)null);
        inventory.Setup(x => x.GetLiveRecordsAsync("league", "Spring 2026")).ReturnsAsync(new List<FieldInventoryLiveRecordEntity> {
            Record("one", "2026-04-01", "09:00", "13:30"), Record("two", "2026-04-02", "09:00", "10:30"),
            Record("other", "2026-04-03", "09:00", "10:30", "OTHER")
        });
    }

    [Fact]
    public async Task PredictedAllocationsAreWeeklyPracticeOnlyAndUnassignedCoachesCanSubmit()
    {
        preferences.Allocations.AddRange([
            new("barcroft/field-3", "D", "2027-04-13", "2027-06-09", "Sat", "09:00", "12:00"),
            new("highview/field", "D", "2027-03-15", "2027-06-09", "Sun", "09:30", "11:00"),
            new("other/field", "OTHER", "2027-03-15", "2027-06-09", "Sun", "09:30", "11:00")]);
        fields.Setup(x => x.GetFieldByKeyAsync("league", "barcroft/field-3")).ReturnsAsync(new TableEntity("p", "r") { ["DisplayName"] = "Barcroft #3" });
        memberships.Setup(x => x.GetMembershipAsync("unassigned", "league")).ReturnsAsync(Member("Coach", "D", ""));
        memberships.Setup(x => x.GetMembershipAsync("another", "league")).ReturnsAsync(Member("Coach", "D", ""));
        var service = Signup();
        var view = await service.GetAsync(null, "unassigned", context);
        Assert.Equal("Spring 2027", view.SeasonLabel);
        Assert.True(view.Predicted);
        Assert.Equal(3, view.Options.Count);
        Assert.Equal("Barcroft #3", view.Options.First(x => x.FieldId == "barcroft/field-3").FieldName);
        Assert.Equal("2027-04-17", view.Options.First(x => x.FieldId == "barcroft/field-3").Date);
        Assert.True(view.Options.All(x => x.RecursWeekly && x.EndsOn == "2027-06-09"));
        var ids = view.Options.Take(2).Select(x => x.Id).ToList();
        await service.SaveAsync(view.SeasonLabel, new(ids), "unassigned", context);
        await service.SaveAsync(view.SeasonLabel, new(ids), "another", context);
        var admin = await service.GetAsync(view.SeasonLabel, "admin", context);
        Assert.Equal(2, admin.Teams.Count);
        Assert.All(admin.Teams, p => Assert.Equal("", p.TeamId));
        Assert.Equal(2, admin.Conflicts.Count);
        Assert.All(admin.Conflicts, c => Assert.Equal(2, c.TeamIds.Count));
        Assert.Equal(ids, (await service.GetAsync(view.SeasonLabel, "unassigned", context)).OptionIds);
        Assert.Empty((await service.GetAsync(view.SeasonLabel, "a", context)).OptionIds);
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.SaveAsync(view.SeasonLabel, new([ids[0], ids[0]]), "unassigned", context));
        memberships.Setup(x => x.GetMembershipAsync("unassigned", "league")).ReturnsAsync(Member("Coach", "D", "A"));
        await service.SaveAsync(view.SeasonLabel, new(ids), "unassigned", context);
        Assert.Equal(2, (await service.GetAsync(view.SeasonLabel, "admin", context)).Teams.Count);
        Assert.Contains((await service.GetAsync(view.SeasonLabel, "admin", context)).Teams, p => p.TeamId == "A" && p.CoachUserId == "unassigned");
    }

    [Fact]
    public async Task PreferencesRequireTwoOrThreeDistinctOptionsAndPersistRank()
    {
        var service = Signup();
        var view = await service.GetAsync(null, "a", context);
        Assert.Equal(4, view.Options.Count);
        Assert.Equal("historical.xlsx", view.Source);
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.SaveAsync("Spring 2026", new(["x"]), "a", context));
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.SaveAsync("Spring 2026", new([view.Options[0].Id, view.Options[0].Id]), "a", context));
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.SaveAsync("Spring 2026", new([view.Options[0].Id, view.Options[1].Id, view.Options[2].Id, view.Options[3].Id]), "a", context));
        var ids = new List<string> { view.Options[2].Id, view.Options[0].Id, view.Options[1].Id };
        var saved = await service.SaveAsync("Spring 2026", new(ids), "a", context);
        Assert.Equal(ids, saved.OptionIds);
        Assert.Equal(ids, (await service.GetAsync("Spring 2026", "a", context)).OptionIds);
        Assert.Equal(ids, (await service.GetAsync("Spring 2026", "admin", context)).Teams.Single().OptionIds);
        Assert.Equal("A", preferences.Items.Single().TeamId);
    }

    [Fact]
    public async Task SnakeDraftEnforcesTurnsEligibilityAndConcurrentPicks()
    {
        var service = Draft();
        await service.ConfigureAsync("Spring", "D", new(["A", "B", "C"], 2), "admin", context);
        var import = await service.ImportAsync("Spring", "D", "roster.csv", Encoding.UTF8.GetBytes("playerId,name,rank\n1,One,1\n2,Two,2\n3,Three,3\n4,Four,4\n5,Five,5\n6,Six,6\n7,Seven,7"), "admin", context);
        Assert.Equal(7, import.Imported);
        var started = await service.StartAsync("Spring", "D", "admin", context);
        Assert.Equal("A", started.Current!.TeamId);
        Assert.Equal("B", started.Next!.TeamId);
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.PickAsync("Spring", "D", new("1", 1), "b", context));
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.PickAsync("Spring", "D", new("1", 1), "other", context));
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.PickAsync("Spring", "D", new("missing", 1), "a", context));
        var one = await service.PickAsync("Spring", "D", new("1", 1), "a", context);
        Assert.Equal("B", one.Current!.TeamId);
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.PickAsync("Spring", "D", new("2", 1), "b", context));
        await service.PickAsync("Spring", "D", new("2", 2), "b", context);
        var round = await service.PickAsync("Spring", "D", new("3", 3), "c", context);
        Assert.Equal("C", round.Current!.TeamId);
        Assert.Equal("B", round.Next!.TeamId);
        await service.PickAsync("Spring", "D", new("4", 4), "c", context);
        await service.PickAsync("Spring", "D", new("5", 5), "b", context);
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.PickAsync("Spring", "D", new("1", 6), "a", context));
        var end = await service.PickAsync("Spring", "D", new("6", 6), "a", context);
        Assert.Equal("completed", end.Status);
        Assert.Null(end.Current);
        Assert.Equal(new[] { "A", "B", "C", "C", "B", "A" }, end.Picks.Select(p => p.TeamId));
    }

    [Fact]
    public async Task ConcurrentPicksRejectStaleTurnAndPersonalRankingsStayPrivate()
    {
        var service = Draft();
        await service.ConfigureAsync("Spring", "D", new(["A", "B"], 2), "admin", context);
        await service.ImportAsync("Spring", "D", "roster.csv", Encoding.UTF8.GetBytes("playerId,name\n1,One\n2,Two\n3,Three\n4,Four"), "admin", context);
        await service.StartAsync("Spring", "D", "admin", context);
        await service.PrioritiesAsync("Spring", "D", new(["2", "1"]), "a", context);
        Assert.Empty((await service.GetAsync("Spring", "D", "b", context)).Priorities);
        draft.Gate = true;
        var first = service.PickAsync("Spring", "D", new("1", 1), "a", context);
        var second = service.PickAsync("Spring", "D", new("2", 1), "a", context);
        var results = await Task.WhenAll(first.ContinueWith(t => t.IsCompletedSuccessfully), second.ContinueWith(t => t.IsCompletedSuccessfully));
        Assert.Equal(1, results.Count(x => x));
        Assert.Single((await service.GetAsync("Spring", "D", "admin", context)).Picks);
    }

    [Fact]
    public async Task InvalidRosterIsTransactionalAndShowsRows()
    {
        var service = Draft();
        var result = await service.ImportAsync("Spring", "D", "roster.csv", Encoding.UTF8.GetBytes("playerId,name\n1,One\n1,Duplicate\n2,"), "admin", context);
        Assert.Equal(0, result.Imported);
        Assert.Contains(result.Errors, e => e.Row == 3 && e.Message.Contains("Duplicate"));
        Assert.Contains(result.Errors, e => e.Row == 4);
        Assert.Empty(draft.Players);
        Assert.Empty((await service.GetAsync("Spring", "D", "admin", context)).Players);
    }

    [Fact]
    public async Task ExcelRosterUsesTheSameValidation()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            Write(archive, "xl/workbook.xml", "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Roster\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Write(archive, "xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            Write(archive, "xl/worksheets/sheet1.xml", "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData><row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>playerId</t></is></c><c r=\"B1\" t=\"inlineStr\"><is><t>name</t></is></c><c r=\"C1\" t=\"inlineStr\"><is><t>school</t></is></c><c r=\"D1\" t=\"inlineStr\"><is><t>position</t></is></c></row><row r=\"2\"><c r=\"A2\" t=\"inlineStr\"><is><t>P1</t></is></c><c r=\"B2\" t=\"inlineStr\"><is><t>Player One</t></is></c><c r=\"C2\" t=\"inlineStr\"><is><t>West</t></is></c><c r=\"D2\" t=\"inlineStr\"><is><t>Pitcher</t></is></c></row></sheetData></worksheet>");
        }
        var result = await Draft().ImportAsync("Spring", "D", "roster.xlsx", stream.ToArray(), "admin", context);
        Assert.Equal(1, result.Imported);
        Assert.Empty(result.Errors);
        Assert.Equal("Player One", draft.Players.Single().Name);
        Assert.Equal("West", draft.Players.Single().School);
        Assert.Equal("Pitcher", draft.Players.Single().Position);
    }

    [Fact]
    public async Task CommissionerCanPauseResumeSkipAndExportWithoutAutoPicking()
    {
        var service = Draft();
        await service.ConfigureAsync("Spring", "D", new(["A", "B"], 1), "admin", context);
        await service.ImportAsync("Spring", "D", "roster.csv", Encoding.UTF8.GetBytes("playerId,name\n1,One\n2,Two"), "admin", context);
        await service.StartAsync("Spring", "D", "admin", context);
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.ControlAsync("Spring", "D", new("pause", null), "a", context));
        Assert.Equal("paused", (await service.ControlAsync("Spring", "D", new("pause", null), "admin", context)).Status);
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.PickAsync("Spring", "D", new("1", 1), "a", context));
        Assert.Equal("active", (await service.ControlAsync("Spring", "D", new("resume", null), "admin", context)).Status);
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.ControlAsync("Spring", "D", new("skip", 2), "admin", context));
        var skipped = await service.ControlAsync("Spring", "D", new("skip", 1), "admin", context);
        Assert.True(skipped.Picks.Single().Skipped);
        Assert.Null(skipped.Picks.Single().PlayerId);
        Assert.Equal("admin", skipped.Picks.Single().Actor);
        var end = await service.PickAsync("Spring", "D", new("1", 2), "b", context);
        Assert.Equal("completed", end.Status);
        Assert.DoesNotContain("One", await service.ExportAsync("Spring", "D", "A", "a", context));
        Assert.Contains("One", await service.ExportAsync("Spring", "D", "B", "admin", context));
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.ExportAsync("Spring", "D", "B", "a", context));
    }

    [Fact]
    public async Task TimeoutUsesPrivateCoachPrioritiesThenRosterRankAndStableId()
    {
        var clock = new ManualClock();
        var service = Draft(clock);
        await service.ConfigureAsync("Spring", "D", new(["A", "B"], 2), "admin", context);
        await service.ImportAsync("Spring", "D", "roster.csv", Encoding.UTF8.GetBytes("playerId,name,rank\n3,Third,2\n2,Second,1\n1,First,1\n4,Fourth,3"), "admin", context);
        await service.PrioritiesAsync("Spring", "D", new(["3", "2"]), "a", context);
        var start = await service.StartAsync("Spring", "D", "admin", context);
        Assert.Equal(120, start.TurnSeconds);
        Assert.Equal(clock.GetUtcNow().AddSeconds(180), start.TurnDeadline);
        clock.Advance(180);
        var timeout = await service.GetAsync("Spring", "D", "b", context);
        var first = Assert.Single(timeout.Picks);
        Assert.Equal("3", first.PlayerId);
        Assert.Equal("timeout", first.Source);
        Assert.Equal("coach-priority", first.Reason);
        Assert.Equal("auto-draft", first.Actor);
        Assert.Equal(start.TurnDeadline, first.PickedAt);
        Assert.Empty(timeout.Priorities);
        Assert.Contains("timeout", await service.ExportAsync("Spring", "D", "A", "a", context));
        clock.Advance(180);
        var next = await service.GetAsync("Spring", "D", "admin", context);
        Assert.Equal("1", next.Picks[1].PlayerId);
        Assert.Equal("roster-rank", next.Picks[1].Reason);
        clock.Advance(120);
        await service.GetAsync("Spring", "D", "admin", context);
        clock.Advance(120);
        var end = await service.GetAsync("Spring", "D", "admin", context);
        Assert.Equal("completed", end.Status);
        Assert.Null(end.Current);
        Assert.Null(end.TurnDeadline);
        Assert.Equal("2", end.Picks[2].PlayerId);
        Assert.Equal("4", end.Picks[3].PlayerId);
        Assert.Equal("roster-rank", end.Picks[3].Reason);
    }

    [Fact]
    public async Task ConsecutiveExpiredTurnsUseEachDeadlineAndCompleteWithoutDuplicatePicks()
    {
        var clock = new ManualClock();
        var service = Draft(clock);
        await service.ConfigureAsync("Spring", "D", new(["A", "B", "C"], 2), "admin", context);
        await service.ImportAsync("Spring", "D", "roster.csv", Encoding.UTF8.GetBytes("playerId,name\n6,Six\n5,Five\n4,Four\n3,Three\n2,Two\n1,One"), "admin", context);
        var start = await service.StartAsync("Spring", "D", "admin", context);
        clock.Advance(900);
        var end = await service.GetAsync("Spring", "D", "admin", context);
        Assert.Equal("completed", end.Status);
        Assert.Equal(new[] { "A", "B", "C", "C", "B", "A" }, end.Picks.Select(p => p.TeamId));
        Assert.Equal(new[] { "1", "2", "3", "4", "5", "6" }, end.Picks.Select(p => p.PlayerId));
        for (var i = 0; i < end.Picks.Count; i++) Assert.Equal(start.TurnDeadline!.Value.AddSeconds(i < 3 ? i * 180 : 360 + (i - 2) * 120), end.Picks[i].PickedAt);
        Assert.All(end.Picks, p => { Assert.Equal("timeout", p.Source); Assert.Equal("roster-rank", p.Reason); });
        Assert.Equal(6, (await service.GetAsync("Spring", "D", "admin", context)).Picks.Count);
    }

    [Fact]
    public async Task PausePreservesRemainingTimeAndResumeStartsFreshFromThatRemainingWindow()
    {
        var clock = new ManualClock();
        var service = Draft(clock);
        await service.ConfigureAsync("Spring", "D", new(["A", "B"], 1), "admin", context);
        await service.ImportAsync("Spring", "D", "roster.csv", Encoding.UTF8.GetBytes("playerId,name\n1,One\n2,Two"), "admin", context);
        await service.StartAsync("Spring", "D", "admin", context);
        clock.Advance(45);
        var paused = await service.ControlAsync("Spring", "D", new("pause", null), "admin", context);
        Assert.Equal(135, paused.RemainingSeconds);
        Assert.Null(paused.TurnDeadline);
        clock.Advance(1000);
        Assert.Empty((await service.GetAsync("Spring", "D", "admin", context)).Picks);
        var resumed = await service.ControlAsync("Spring", "D", new("resume", null), "admin", context);
        Assert.Equal(clock.GetUtcNow().AddSeconds(135), resumed.TurnDeadline);
        clock.Advance(134);
        Assert.Empty((await service.GetAsync("Spring", "D", "a", context)).Picks);
        clock.Advance(1);
        var pick = (await service.GetAsync("Spring", "D", "a", context)).Picks.Single();
        Assert.Equal("1", pick.PlayerId);
        Assert.Equal("timeout", pick.Source);
    }

    [Fact]
    public async Task ExpiredManualPickLosesToTimeoutAndRetriesNeverDuplicate()
    {
        var clock = new ManualClock();
        var service = Draft(clock);
        await service.ConfigureAsync("Spring", "D", new(["A", "B"], 1), "admin", context);
        await service.ImportAsync("Spring", "D", "roster.csv", Encoding.UTF8.GetBytes("playerId,name\n1,One\n2,Two"), "admin", context);
        await service.PrioritiesAsync("Spring", "D", new(["2"]), "a", context);
        await service.StartAsync("Spring", "D", "admin", context);
        clock.Advance(180);
        draft.Gate = true;
        var manual = service.PickAsync("Spring", "D", new("1", 1), "a", context);
        var read = service.GetAsync("Spring", "D", "b", context);
        var manualResult = await manual.ContinueWith(t => t.IsCompletedSuccessfully);
        Assert.False(manualResult);
        var board = await read;
        Assert.Single(board.Picks);
        Assert.Equal("2", board.Picks.Single().PlayerId);
        Assert.Equal("timeout", board.Picks.Single().Source);
        Assert.Equal("B", board.Current!.TeamId);
        Assert.Equal(2, board.Current.Overall);
    }

    [Fact]
    public async Task LegacyActiveBoardsStartClockOnFirstReadAndEmptyOrExhaustedPrioritiesFallback()
    {
        var clock = new ManualClock();
        var service = Draft(clock);
        await service.ConfigureAsync("Spring", "D", new(["A", "B"], 1), "admin", context);
        await service.ImportAsync("Spring", "D", "roster.csv", Encoding.UTF8.GetBytes("playerId,name,rank\n1,One,2\n2,Two,1"), "admin", context);
        var (legacy, etag) = await draft.GetAsync("league", "Spring", "D");
        legacy.Status = "active";
        legacy.TurnDeadline = null;
        await draft.SaveAsync("league", "Spring", "D", legacy, etag);
        var board = await service.GetAsync("Spring", "D", "admin", context);
        Assert.Equal(clock.GetUtcNow().AddSeconds(180), board.TurnDeadline);
        await service.PrioritiesAsync("Spring", "D", new([]), "a", context);
        clock.Advance(180);
        Assert.Equal("2", (await service.GetAsync("Spring", "D", "admin", context)).Picks.Single().PlayerId);
        await service.PrioritiesAsync("Spring", "D", new(["2"]), "b", context);
        clock.Advance(180);
        var end = await service.GetAsync("Spring", "D", "admin", context);
        Assert.Equal("completed", end.Status);
        Assert.Equal("roster-rank", end.Picks[1].Reason);
        Assert.Equal("1", end.Picks[1].PlayerId);
    }

    [Theory]
    [InlineData("priority", "9", "coach-priority")]
    [InlineData("both", "4", "school-position")]
    [InlineData("position", "3", "position")]
    [InlineData("school", "2", "school")]
    [InlineData("roster", "1", "roster-rank")]
    [InlineData("none", "1", "roster-rank")]
    public async Task TimeoutUsesEveryPreferenceTierAndPrivateSelections(string tier, string expected, string reason)
    {
        var clock = new ManualClock();
        var service = Draft(clock);
        await service.ConfigureAsync("Spring", "D", new(["A", "B"], 1), "admin", context);
        await service.ImportAsync("Spring", "D", "roster.csv", Encoding.UTF8.GetBytes("playerId,name,rank,school,position\n1,One,1,Other,Other\n2,Two,2,West,Other\n3,Three,3,Other,Pitcher\n4,Four,4,West,Pitcher\n5,Five,5,East,Catcher\n6,Six,4,West,Pitcher\n7,Seven,7,West,Pitcher\n8,Eight,,West,Pitcher\n9,Nine,,Other,Other"), "admin", context);
        var playerIds = tier == "priority" ? new List<string> { "9" } : [];
        var schools = tier is "both" or "school" or "priority" ? new List<string> { " West " } : tier == "position" ? new List<string> { "East" } : [];
        var positions = tier is "both" or "position" or "priority" ? new List<string> { " PITCHER " } : [];
        await service.PrioritiesAsync("Spring", "D", new(playerIds, schools, positions), "a", context);
        Assert.Empty((await service.GetAsync("Spring", "D", "b", context)).PreferredSchools);
        Assert.Empty((await service.GetAsync("Spring", "D", "admin", context)).PreferredPositions);
        var own = await service.GetAsync("Spring", "D", "a", context);
        Assert.Equal(schools.Select(x => x.Trim()).ToList(), own.PreferredSchools);
        Assert.Equal(positions.Select(x => x.Trim().Equals("PITCHER") ? "Pitcher" : x.Trim()).ToList(), own.PreferredPositions);
        await service.StartAsync("Spring", "D", "admin", context);
        clock.Advance(180);
        var board = await service.GetAsync("Spring", "D", "admin", context);
        Assert.Equal(expected, board.Picks.Single().PlayerId);
        Assert.Equal(reason, board.Picks.Single().Reason);
        Assert.Contains(reason, await service.ExportAsync("Spring", "D", "A", "a", context));
    }

    [Fact]
    public async Task ExhaustedPriorityFallsThroughToSchoolAndPositionAndRosterTiesUseOrdinalId()
    {
        var clock = new ManualClock();
        var service = Draft(clock);
        await service.ConfigureAsync("Spring", "D", new(["A", "B"], 2), "admin", context);
        await service.ImportAsync("Spring", "D", "roster.csv", Encoding.UTF8.GetBytes("playerId,name,rank,school,position\n9,Nine,,Other,Other\n1,One,1,Other,Other\n2,Two,2,West,Pitcher\n3,Three,2,West,Pitcher\n4,Four,3,West,Pitcher"), "admin", context);
        await service.PrioritiesAsync("Spring", "D", new(["9"], ["West"], ["Pitcher"]), "a", context);
        await service.StartAsync("Spring", "D", "admin", context);
        await service.PickAsync("Spring", "D", new("9", 1), "a", context);
        await service.PickAsync("Spring", "D", new("1", 2), "b", context);
        await service.PickAsync("Spring", "D", new("4", 3), "b", context);
        clock.Advance(120);
        var pick = (await service.GetAsync("Spring", "D", "admin", context)).Picks[3];
        Assert.Equal("2", pick.PlayerId);
        Assert.Equal("school-position", pick.Reason);
    }

    [Fact]
    public async Task OptionalMetadataImportsAndInvalidPrivatePreferencesAreRejected()
    {
        var service = Draft();
        var invalid = await service.ImportAsync("Spring", "D", "roster.csv", Encoding.UTF8.GetBytes("playerId,name,rank,school,position\n1,One,1,School," + new string('x', 101)), "admin", context);
        Assert.Contains(invalid.Errors, e => e.Row == 2);
        var result = await service.ImportAsync("Spring", "D", "roster.csv", Encoding.UTF8.GetBytes("playerId,name,rank,school,position\n1,One,1, School , Pitcher \n2,Two,2,,\n3,Three,3,School,Catcher"), "admin", context);
        Assert.Equal(3, result.Imported);
        Assert.Equal("School", draft.Players[0].School);
        Assert.Equal("Pitcher", draft.Players[0].Position);
        Assert.Null(draft.Players[1].School);
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.PrioritiesAsync("Spring", "D", new([], ["Unknown"], []), "a", context));
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.PrioritiesAsync("Spring", "D", new([], [], ["Pitcher", " pitcher "]), "a", context));
        await service.PrioritiesAsync("Spring", "D", new([], [" School "], [" Pitcher "]), "a", context);
        var saved = await service.PrioritiesAsync("Spring", "D", new(["1"]), "a", context);
        Assert.Equal(["School"], saved.PreferredSchools);
        Assert.Equal(["Pitcher"], saved.PreferredPositions);
        Assert.Equal(["1"], saved.Priorities);
    }

    [Fact]
    public async Task PracticeConflictsAreVisibleAndAssignmentsAreExplicitAndExclusive()
    {
        var service = Signup();
        var view = await service.GetAsync("Spring 2026", "a", context);
        var ids = new List<string> { view.Options[0].Id, view.Options[1].Id };
        await service.SaveAsync("Spring 2026", new(ids), "a", context);
        await service.SaveAsync("Spring 2026", new(ids), "b", context);
        Assert.Equal(2, (await service.GetAsync("Spring 2026", "admin", context)).Conflicts.Count);
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.AssignAsync("Spring 2026", new("A", "D", ids[0]), "a", context));
        await service.AssignAsync("Spring 2026", new("A", "D", ids[0]), "admin", context);
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.AssignAsync("Spring 2026", new("B", "D", ids[0]), "admin", context));
        await service.AssignAsync("Spring 2026", new("A", "D", ids[0], true), "admin", context);
        await service.AssignAsync("Spring 2026", new("B", "D", ids[0]), "admin", context);
        Assert.Equal("B", (await service.GetAsync("Spring 2026", "admin", context)).Assignments.Single().TeamId);
    }

    [Fact]
    public async Task GradeCapsUseCeilingPoolRatioAndRemainFeasibleForACompleteDraft()
    {
        var service = Draft();
        await service.ConfigureAsync("Spring", "D", new(["A","B","C"], 2, new(GradeBalance: true)), "admin", context);
        await service.ImportAsync("Spring", "D", "roster.csv", Encoding.UTF8.GetBytes("playerId,name,grade\n1,One,4\n2,Two,4\n3,Three,4\n4,Four,4\n5,Five,5\n6,Six,5"), "admin", context);
        var view = await service.StartAsync("Spring", "D", "admin", context);
        Assert.Equal(2, view.GradeCaps!["4"]); Assert.Equal(1, view.GradeCaps!["5"]);
        await service.PickAsync("Spring", "D", new("1",1), "a", context);
        await service.PickAsync("Spring", "D", new("2",2), "b", context);
        await service.PickAsync("Spring", "D", new("3",3), "c", context);
        await service.PickAsync("Spring", "D", new("4",4), "c", context);
        await service.PickAsync("Spring", "D", new("5",5), "b", context);
        var end = await service.PickAsync("Spring", "D", new("6",6), "a", context);
        Assert.Equal("completed", end.Status);
        Assert.All(end.Teams, t => Assert.True(end.Picks.Where(p => p.TeamId == t.TeamId && p.PlayerId is "5" or "6").Count() <= 1));
        Assert.All(end.Teams, t => Assert.True(end.Picks.Where(p => p.TeamId == t.TeamId && p.PlayerId is "1" or "2" or "3" or "4").Count() <= 2));
    }

    [Fact]
    public async Task EvaluationGateCapsAndFallbackApplyToManualAndTimeout()
    {
        var clock = new ManualClock();
        var service = Draft(clock);
        await service.ConfigureAsync("Spring", "D", new(["A","B"], 2, new(GradeBalance: true, EvaluationGate: true, TierCaps: new() { ["A"]=1 })), "admin", context);
        await service.ImportAsync("Spring", "D", "roster.csv", Encoding.UTF8.GetBytes("playerId,name,grade,evaluated,evaluationRank,tier\n1,One,4,true,1,A\n2,Two,4,true,2,A\n3,Three,5,false,,B\n4,Four,5,false,,B"), "admin", context);
        await service.StartAsync("Spring", "D", "admin", context);
        var gate = await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.PickAsync("Spring","D",new("3",1),"a",context));
        Assert.Contains("Evaluated", gate.Message);
        await service.PickAsync("Spring","D",new("1",1),"a",context);
        await service.PickAsync("Spring","D",new("2",2),"b",context);
        await service.PickAsync("Spring","D",new("3",3),"b",context);
        clock.Advance(180);
        var end = await service.GetAsync("Spring", "D", "admin", context);
        Assert.Equal("4", end.Picks.Last().PlayerId);
        Assert.Equal("roster-rank", end.Picks.Last().Reason);
        var other = await service.ExportAsync("Spring","D","A","a",context);
        Assert.Contains("evaluationRank", other);
    }

    [Fact]
    public async Task EvaluationFallbackIsExplicitAndAutoPicksUseEvaluationRank()
    {
        var clock = new ManualClock();
        var service = Draft(clock);
        await service.ConfigureAsync("Spring","D",new(["A","B"],2,new(GradeBalance:true,EvaluationGate:true,TierCaps:new() {["A"]=2})), "admin",context);
        await service.ImportAsync("Spring","D","roster.csv",Encoding.UTF8.GetBytes("playerId,name,grade,evaluated,evaluationRank,tier,rank\n1,One,4,true,3,A,1\n2,Two,4,true,1,A,4\n3,Three,4,true,2,A,3\n4,Four,5,false,,B,2"),"admin",context);
        await service.StartAsync("Spring","D","admin",context);
        await service.PickAsync("Spring","D",new("2",1),"a",context);
        await service.PickAsync("Spring","D",new("3",2),"b",context);
        await service.PickAsync("Spring","D",new("1",3),"b",context);
        await service.PrioritiesAsync("Spring","D",new(["1"]), "a",context);
        clock.Advance(180);
        var end = await service.GetAsync("Spring","D","admin",context);
        Assert.Equal("completed",end.Status);
        Assert.Equal("4",end.Picks.Last().PlayerId);
        Assert.Equal("roster-rank",end.Picks.Last().Reason);
    }

    [Fact]
    public async Task EvaluationRankPrecedesRosterRankForTimeoutAndOrdinalIdBreaksTies()
    {
        var clock = new ManualClock();
        var service = Draft(clock);
        await service.ConfigureAsync("Spring","D",new(["A","B"],1,new(EvaluationGate:true)), "admin",context);
        await service.ImportAsync("Spring","D","roster.csv",Encoding.UTF8.GetBytes("playerId,name,rank,evaluated,evaluationRank\nZ,Zed,1,true,2\nB,Bee,2,true,1\nA,Aye,3,true,1"),"admin",context);
        await service.StartAsync("Spring","D","admin",context);
        clock.Advance(180);
        Assert.Equal("A",(await service.GetAsync("Spring","D","admin",context)).Picks.Single().PlayerId);
    }

    [Fact]
    public async Task NoLegalEvaluatedPlayerAllowsExactlyOneNonEvaluatedFallbackAndTierCapsBlockManual()
    {
        var clock = new ManualClock();
        var service = Draft(clock);
        await service.ConfigureAsync("Spring","D",new(["A","B"],2,new(EvaluationGate:true,TierCaps:new() {["A"]=1})), "admin",context);
        await service.ImportAsync("Spring","D","roster.csv",Encoding.UTF8.GetBytes("playerId,name,evaluated,evaluationRank,tier\n1,One,true,1,A\n2,Two,true,2,A\n3,Three,false,,B\n4,Four,false,,B"),"admin",context);
        await service.StartAsync("Spring","D","admin",context);
        await service.PickAsync("Spring","D",new("1",1),"a",context);
        await service.PickAsync("Spring","D",new("2",2),"b",context);
        await service.PickAsync("Spring","D",new("3",3),"b",context);
        clock.Advance(120);
        var end = await service.GetAsync("Spring","D","admin",context);
        Assert.Equal("4",end.Picks.Last().PlayerId);
        Assert.Equal("roster-rank",end.Picks.Last().Reason);
        draft.Reset();
        var separate = Draft();
        await separate.ConfigureAsync("Other","D",new(["A","B"],1,new(EvaluationGate:true,TierCaps:new() {["A"]=0})), "admin",context);
        await separate.ImportAsync("Other","D","roster.csv",Encoding.UTF8.GetBytes("playerId,name,evaluated,tier\n1,One,true,A\n2,Two,false,B"),"admin",context);
        await separate.StartAsync("Other","D","admin",context);
        var fallback = await separate.PickAsync("Other","D",new("2",1),"a",context);
        Assert.Equal("evaluation-fallback",fallback.Picks.Single().Reason);
        Assert.Contains("evaluation-fallback",await separate.ExportAsync("Other","D","A","a",context));
    }

    [Fact]
    public async Task PlacementCostSiblingsUndoAndLotteryAreAuditable()
    {
        var service = Draft();
        await service.ConfigureAsync("Spring","D",new(["A","B"],3,new(PlacementRound:2, AllowAssistantChild:true)), "admin",context);
        await service.ImportAsync("Spring","D","roster.csv",Encoding.UTF8.GetBytes("playerId,name,siblingGroup,coachChildOfTeam\n1,One,family,A\n2,Two,family,\n3,Three,,\n4,Four,,\n5,Five,,\n6,Six,,"),"admin",context);
        var lottery = await service.ControlAsync("Spring","D",new("lottery"),"admin",context);
        Assert.Equal("lottery",lottery.Audit!.Single().Action);
        Assert.Equal(2,lottery.Teams.Count);
        await service.ConfigureAsync("Spring","D",new(["A","B"],3,new(PlacementRound:2,AllowAssistantChild:true)),"admin",context);
        var placed = await service.PlaceAsync("Spring","D",new("A","1","Head coach child"),"admin",context);
        Assert.Equal(4,placed.Picks[0].Overall);
        Assert.Equal(5,placed.Picks[1].Overall);
        Assert.Equal("sibling",placed.Picks[1].Source);
        Assert.Equal("1",placed.Picks[1].SiblingOf);
        await Assert.ThrowsAsync<ApiGuards.HttpError>(() => service.PlaceAsync("Spring","D",new("A","3","Assistant",2,"assistant"),"admin",context));
        await service.ControlAsync("Spring","D",new("undo",Reason:"correct placement"),"admin",context);
        Assert.Empty((await service.GetAsync("Spring","D","admin",context)).Picks);
        await service.PlaceAsync("Spring","D",new("A","1","Head coach child"),"admin",context);
        await service.StartAsync("Spring","D","admin",context);
        var picked = await service.PickAsync("Spring","D",new("3",1),"a",context);
        Assert.Equal(2,picked.Current!.Overall);
        var undo = await service.ControlAsync("Spring","D",new("undo",1,"wrong player"),"admin",context);
        Assert.Equal(1,undo.Current!.Overall);
        Assert.DoesNotContain(undo.Picks,p => p.PlayerId == "3");
        Assert.Contains(undo.Audit!,a => a.Action == "undo" && a.Reason == "wrong player");
    }

    [Fact]
    public async Task ReorderingSetupRemapsPlacementAndSiblingSlotsToTheirTeam()
    {
        var service = Draft();
        await service.ConfigureAsync("Spring","D",new(["A","B"],3,new(PlacementRound:2)), "admin",context);
        await service.ImportAsync("Spring","D","roster.csv",Encoding.UTF8.GetBytes("playerId,name,siblingGroup\n1,One,family\n2,Two,family\n3,Three,\n4,Four,\n5,Five,\n6,Six,"),"admin",context);
        await service.PlaceAsync("Spring","D",new("A","1","coach child"),"admin",context);
        var order = await service.ConfigureAsync("Spring","D",new(["B","A"],3,new(PlacementRound:2)),"admin",context);
        Assert.Equal(3,order.Picks[0].Overall);
        Assert.Equal(6,order.Picks[1].Overall);
        Assert.All(order.Picks,p => Assert.Equal("A",p.TeamId));
        Assert.Equal(1,(await service.StartAsync("Spring","D","admin",context)).Current!.Overall);
    }

    [Fact]
    public async Task ImportsOptionalFairnessMetadataAndWarnsOnAssignedOrTopPreferredNight()
    {
        var service = Draft();
        var bad = await service.ImportAsync("Spring","D","roster.csv",Encoding.UTF8.GetBytes("playerId,name,grade,evaluated,evaluationRank,tier,unavailableNight\n1,One,6,maybe,0,,\"Mon,Tue\""),"admin",context);
        Assert.True(bad.Errors.Count >= 4);
        var good = await service.ImportAsync("Spring","D","roster.csv",Encoding.UTF8.GetBytes("playerId,name,grade,evaluated,evaluationRank,tier,unavailableNight\n1,One,4th,true,1,A,Monday\n2,Two,5,false,,B,Sunday"),"admin",context);
        Assert.Equal(2,good.Imported);
        Assert.Equal("4",draft.Players[0].Grade); Assert.Equal("Mon",draft.Players[0].UnavailableNight);
        await preferences.SaveAsync("league","Spring",new("A","A","D",["predicted|field|2027-03-15|540"],DateTimeOffset.UtcNow,"a"));
        await preferences.SaveAsync("league","Spring",new("B","B","D",["predicted|field|2027-03-16|540"],DateTimeOffset.UtcNow,"b"));
        var coach = await service.GetAsync("Spring","D","a",context);
        Assert.Equal("Mon",coach.PracticeNights!["A"]); Assert.False(coach.PracticeNights.ContainsKey("B"));
        var admin = await service.GetAsync("Spring","D","admin",context);
        Assert.Equal("Tue",admin.PracticeNights!["B"]);
        Assert.True(await preferences.SaveAssignmentsAsync("league","Spring",[new("predicted|field|2027-03-17|540","A","D","admin",DateTimeOffset.UtcNow)],null));
        Assert.Equal("Wed",(await service.GetAsync("Spring","D","a",context)).PracticeNights!["A"]);
    }

    private static void Write(ZipArchive archive, string path, string content)
    {
        using var writer = new StreamWriter(archive.CreateEntry(path).Open());
        writer.Write(content);
    }

    private PracticeSignupService Signup() => new(preferences, inventory.Object, memberships.Object, teams.Object, divisions.Object, fields.Object);
    private DraftService Draft(TimeProvider? clock = null) => new(draft, memberships.Object, teams.Object, clock, preferences);
    private static TableEntity Member(string role, string division, string team) => new("u", "league") { ["Role"] = role, ["Division"] = division, ["TeamId"] = team };
    private static TableEntity Team(string id) => new("p", id) { ["Name"] = id };
    private static FieldInventoryLiveRecordEntity Record(string id, string date, string start, string end, string division = "D") => new() { Id = id, FieldId = id, FieldName = id, Date = date, StartTime = start, EndTime = end, AssignedDivision = division, AvailabilityStatus = "available", UtilizationStatus = "not_used", SourceWorkbookUrl = "historical.xlsx" };

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset time = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => time;
        public void Advance(int seconds) => time = time.AddSeconds(seconds);
    }

    private sealed class MemoryPreferences : IPracticeSignupRepository
    {
        public List<PracticePreference> Items { get; } = [];
        public List<PredictedPracticeAllocation> Allocations { get; } = [];
        private List<PracticeAssignment> assignments = [];
        private int revision;
        public Task<List<PracticePreference>> ListAsync(string league, string season) => Task.FromResult(Items.ToList());
        public Task<List<PredictedPracticeAllocation>> AllocationsAsync(string league) => Task.FromResult(Allocations.ToList());
        public Task SaveAsync(string league, string season, PracticePreference preference) { Items.RemoveAll(x => x.Division == preference.Division && (string.IsNullOrWhiteSpace(preference.TeamId) ? x.CoachUserId == preference.CoachUserId && x.TeamId == "" : x.TeamId == preference.TeamId)); Items.Add(preference); return Task.CompletedTask; }
        public Task DeleteAsync(string league, string season, PracticePreference preference) { Items.Remove(preference); return Task.CompletedTask; }
        public Task<(List<PracticeAssignment> Items, string? ETag)> AssignmentsAsync(string league, string season) => Task.FromResult((assignments.ToList(), revision == 0 ? null : revision.ToString()));
        public Task<bool> SaveAssignmentsAsync(string league, string season, List<PracticeAssignment> values, string? etag) { if ((revision == 0 ? null : revision.ToString()) != etag) return Task.FromResult(false); assignments = values.ToList(); revision++; return Task.FromResult(true); }
    }

    private sealed class MemoryDraft : IDraftRepository
    {
        private readonly SemaphoreSlim gate = new(1, 1);
        private readonly TaskCompletionSource simultaneous = new();
        private int readers;
        public bool Gate;
        public List<DraftPlayer> Players { get; } = [];
        private DraftBoardState state = new();
        private readonly Dictionary<string, List<string>> priorities = new();
        private readonly Dictionary<string, DraftCoachPreferences> coachPreferences = new();
        private int revision;
        public void Reset() { state = new(); Players.Clear(); priorities.Clear(); coachPreferences.Clear(); revision = 0; }
        public async Task<(DraftBoardState State, string? ETag)> GetAsync(string league, string season, string division)
        {
            await gate.WaitAsync();
            var snapshot = (JsonSerializer.Deserialize<DraftBoardState>(JsonSerializer.Serialize(state))!, revision == 0 ? null : revision.ToString());
            gate.Release();
            if (Gate && Interlocked.Increment(ref readers) <= 2) { if (readers == 2) simultaneous.SetResult(); await simultaneous.Task; }
            return snapshot;
        }
        public async Task<bool> SaveAsync(string league, string season, string division, DraftBoardState next, string? etag)
        {
            await gate.WaitAsync();
            try { if ((revision == 0 ? null : revision.ToString()) != etag) return false; state = next; revision++; return true; } finally { gate.Release(); }
        }
        public Task<List<DraftPlayer>> PlayersAsync(string league, string importId) => Task.FromResult(Players.ToList());
        public Task ImportPlayersAsync(string league, string importId, List<DraftPlayer> players) { Players.AddRange(players); return Task.CompletedTask; }
        public Task DeleteImportAsync(string league, string importId) { Players.Clear(); return Task.CompletedTask; }
        public Task<List<string>> PrioritiesAsync(string league, string season, string division, string user) => Task.FromResult(priorities.TryGetValue(user, out var result) ? result : []);
        public Task SavePrioritiesAsync(string league, string season, string division, string user, List<string> value) { priorities[user] = value; return Task.CompletedTask; }
        public Task<DraftCoachPreferences> CoachPreferencesAsync(string league, string season, string division, string user) => Task.FromResult(coachPreferences.TryGetValue(user, out var value) ? value : new DraftCoachPreferences(priorities.TryGetValue(user, out var ids) ? ids : [], [], []));
        public Task SaveCoachPreferencesAsync(string league, string season, string division, string user, DraftCoachPreferences value) { coachPreferences[user] = value; priorities[user] = value.PlayerIds; return Task.CompletedTask; }
        public Task<List<string>> PriorityUsersAsync(string league, string season, string division) => Task.FromResult(priorities.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList());
    }
}
