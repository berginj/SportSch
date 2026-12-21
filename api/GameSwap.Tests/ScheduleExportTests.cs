using System.Collections.Generic;
using GameSwap.Functions.Scheduling;
using GameSwap.Functions.Storage;
using Xunit;

namespace GameSwap.Tests;

public class ScheduleExportTests
{
    [Fact]
    public void BuildSportsEngineCsv_EmitsHeaderAndRow()
    {
        var assignments = new List<ScheduleAssignment>
        {
            new(
                SlotId: "slot-1",
                GameDate: "2026-04-06",
                StartTime: "18:00",
                EndTime: "19:00",
                FieldKey: "park/field1",
                HomeTeamId: "A",
                AwayTeamId: "B",
                IsExternalOffer: false)
        };

        var fields = new Dictionary<string, string> { ["park/field1"] = "Park Field 1" };
        var csv = ScheduleExport.BuildSportsEngineCsv(assignments, fields);

        Assert.Contains("Event Type", csv);
        Assert.Contains("Park Field 1", csv);
        Assert.Contains("2026-04-06", csv);
    }

    [Fact]
    public void BuildScheduleExportCsv_MatchesExpectedFixtureFormat()
    {
        var rows = new List<ScheduleExportRow>
        {
            new(
                EventType: "Game",
                Date: "2025-05-10",
                StartTime: "09:00",
                EndTime: "10:30",
                Duration: "90",
                HomeTeam: "Falcons",
                AwayTeam: "Hawks",
                Venue: "Central Park > Field 1",
                Status: "Scheduled"
            ),
            new(
                EventType: "Game",
                Date: "2025-05-11",
                StartTime: "18:00",
                EndTime: "19:00",
                Duration: "60",
                HomeTeam: "Lions",
                AwayTeam: "",
                Venue: "West Side > Field B",
                Status: "Open"
            ),
        };

        var csv = ScheduleExportCsv.Build(rows).Replace("\r\n", "\n");
        var expected = "\"Event Type\",\"Date\",\"Start Time\",\"End Time\",\"Duration\",\"Home Team\",\"Away Team\",\"Venue\",\"Status\"\n"
            + "\"Game\",\"2025-05-10\",\"09:00\",\"10:30\",\"90\",\"Falcons\",\"Hawks\",\"Central Park > Field 1\",\"Scheduled\"\n"
            + "\"Game\",\"2025-05-11\",\"18:00\",\"19:00\",\"60\",\"Lions\",\"\",\"West Side > Field B\",\"Open\"";

        Assert.Equal(expected, csv);
    }

    [Fact]
    public void BuildGameChangerCsv_EmitsCorrectHeaders()
    {
        var assignments = new List<ScheduleAssignment>
        {
            new(
                SlotId: "slot-1",
                GameDate: "2026-04-06",
                StartTime: "18:00",
                EndTime: "19:00",
                FieldKey: "park/field1",
                HomeTeamId: "TeamA",
                AwayTeamId: "TeamB",
                IsExternalOffer: false)
        };

        var fieldDetails = new Dictionary<string, FieldDetails>
        {
            ["park/field1"] = new FieldDetails("Oak Park", "Field 1")
        };

        var csv = ScheduleExport.BuildGameChangerCsv(assignments, fieldDetails);

        Assert.Equal("\"date\",\"time\",\"home\",\"away\",\"location\",\"duration\"", csv.Split('\n')[0].TrimEnd('\r'));
    }

    [Fact]
    public void BuildGameChangerCsv_ConvertsDatesToMMDDYYYY()
    {
        var assignments = new List<ScheduleAssignment>
        {
            new(
                SlotId: "slot-1",
                GameDate: "2026-04-06",
                StartTime: "18:00",
                EndTime: "19:00",
                FieldKey: "park/field1",
                HomeTeamId: "TeamA",
                AwayTeamId: "TeamB",
                IsExternalOffer: false)
        };

        var fieldDetails = new Dictionary<string, FieldDetails>
        {
            ["park/field1"] = new FieldDetails("Oak Park", "Field 1")
        };

        var csv = ScheduleExport.BuildGameChangerCsv(assignments, fieldDetails);

        // Date should be converted from 2026-04-06 to 04/06/2026
        Assert.Contains("04/06/2026", csv);
        Assert.DoesNotContain("2026-04-06", csv);
    }

    [Fact]
    public void BuildGameChangerCsv_Converts24HourTimeTo12Hour()
    {
        var assignments = new List<ScheduleAssignment>
        {
            new(
                SlotId: "slot-1",
                GameDate: "2026-04-06",
                StartTime: "18:00",
                EndTime: "19:00",
                FieldKey: "park/field1",
                HomeTeamId: "TeamA",
                AwayTeamId: "TeamB",
                IsExternalOffer: false)
        };

        var fieldDetails = new Dictionary<string, FieldDetails>
        {
            ["park/field1"] = new FieldDetails("Oak Park", "Field 1")
        };

        var csv = ScheduleExport.BuildGameChangerCsv(assignments, fieldDetails);

        // Time should be converted from 18:00 to 6:00 PM
        Assert.Contains("6:00 PM", csv);
        Assert.DoesNotContain("18:00", csv);
    }

    [Fact]
    public void BuildGameChangerCsv_CombinesLocationAndField()
    {
        var assignments = new List<ScheduleAssignment>
        {
            new(
                SlotId: "slot-1",
                GameDate: "2026-04-06",
                StartTime: "18:00",
                EndTime: "19:00",
                FieldKey: "park/field1",
                HomeTeamId: "TeamA",
                AwayTeamId: "TeamB",
                IsExternalOffer: false)
        };

        var fieldDetails = new Dictionary<string, FieldDetails>
        {
            ["park/field1"] = new FieldDetails("Oak Park", "Field 1")
        };

        var csv = ScheduleExport.BuildGameChangerCsv(assignments, fieldDetails);

        Assert.Contains("\"Oak Park > Field 1\"", csv);
    }

    [Fact]
    public void BuildGameChangerCsv_UsesIntegerDurationInsteadOfGameNumbers()
    {
        var assignments = new List<ScheduleAssignment>
        {
            new(
                SlotId: "slot-1",
                GameDate: "2026-04-06",
                StartTime: "18:00",
                EndTime: "19:00",
                FieldKey: "park/field1",
                HomeTeamId: "TeamA",
                AwayTeamId: "TeamB",
                IsExternalOffer: false),
            new(
                SlotId: "slot-2",
                GameDate: "2026-04-07",
                StartTime: "19:00",
                EndTime: "20:00",
                FieldKey: "park/field2",
                HomeTeamId: "TeamC",
                AwayTeamId: "TeamD",
                IsExternalOffer: false)
        };

        var fieldDetails = new Dictionary<string, FieldDetails>
        {
            ["park/field1"] = new FieldDetails("Oak Park", "Field 1"),
            ["park/field2"] = new FieldDetails("Oak Park", "Field 2")
        };

        var csv = ScheduleExport.BuildGameChangerCsv(assignments, fieldDetails);

        var lines = csv.Split('\n');
        // Header + 2 data rows
        Assert.Equal(3, lines.Length);
        Assert.EndsWith("\"60\"", lines[1].TrimEnd('\r'));
        Assert.EndsWith("\"60\"", lines[2].TrimEnd('\r'));
    }

    [Fact]
    public void GameChangerBuildersMatchAndQuoteCombinedLocationAndTeamIds()
    {
        var assignments = new[] { new ScheduleAssignment("s", "2026-04-06", "18:05", "19:35", "park/field", "Home, A", "Away \"B\"", false) };
        var fields = new Dictionary<string, FieldDetails> { ["park/field"] = new("Park, North", "Field \"1\"") };
        var rows = new[] { new ScheduleExportRow("Game", "2026-04-06", "18:05", "19:35", "90", "Home, A", "Away \"B\"", "Park, North > Field \"1\"", "Scheduled") };
        var expected = "\"date\",\"time\",\"home\",\"away\",\"location\",\"duration\"\n\"04/06/2026\",\"6:05 PM\",\"Home, A\",\"Away \"\"B\"\"\",\"Park, North > Field \"\"1\"\"\",\"90\"";
        Assert.Equal(expected, ScheduleExport.BuildGameChangerCsv(assignments, fields).Replace("\r\n", "\n"));
        Assert.Equal(expected, ScheduleExportCsv.BuildGameChanger(rows).Replace("\r\n", "\n"));
    }

    [Fact]
    public void BuildGameChangerCsv_FallsBackToParsingFieldKey()
    {
        var assignments = new List<ScheduleAssignment>
        {
            new(
                SlotId: "slot-1",
                GameDate: "2026-04-06",
                StartTime: "18:00",
                EndTime: "19:00",
                FieldKey: "oakpark/field1",
                HomeTeamId: "TeamA",
                AwayTeamId: "TeamB",
                IsExternalOffer: false)
        };

        // Empty field details - should fall back to parsing field key
        var fieldDetails = new Dictionary<string, FieldDetails>();

        var csv = ScheduleExport.BuildGameChangerCsv(assignments, fieldDetails);

        // Should parse "oakpark/field1" and use as location/field
        Assert.Contains("oakpark", csv);
        Assert.Contains("field1", csv);
    }
}
