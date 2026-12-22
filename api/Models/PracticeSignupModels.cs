namespace GameSwap.Functions.Models;

public record PracticePreferenceOption(string Id, string FieldId, string FieldName, string Date, string StartTime, string EndTime, string Division, string? EndsOn = null, bool RecursWeekly = false, string? StartsOn = null);
public record PracticePreference(string TeamId, string TeamName, string Division, List<string> OptionIds, DateTimeOffset UpdatedAt, string? CoachUserId = null, string? CoachName = null);
public record PracticePreferenceSave(List<string>? OptionIds);
public record PracticePreferenceView(string SeasonLabel, List<string> Seasons, string Division, string TeamId, string? Source, DateTimeOffset? AsOf, List<PracticePreferenceOption> Options, List<string> OptionIds, List<PracticePreference> Teams, List<PracticeConflict> Conflicts, List<PracticeAssignment> Assignments, bool Predicted = false, List<string>? Divisions = null);
public record PracticeConflict(string OptionId, List<string> TeamIds);
public record PredictedPracticeAllocation(string FieldKey, string Division, string StartsOn, string EndsOn, string DaysOfWeek, string StartTime, string EndTime);
public record PracticeAssignment(string OptionId, string TeamId, string Division, string AssignedBy, DateTimeOffset AssignedAt);
public record PracticeAssignmentRequest(string? TeamId, string? Division, string? OptionId, bool Remove = false);
public record DraftPlayer(string PlayerId, string Name, int? Rank, string? School = null, string? Position = null);
public record DraftTeam(string TeamId, string Name);
public record DraftPick(int Overall, int Round, int PickInRound, string TeamId, string? PlayerId, DateTimeOffset PickedAt, bool Skipped = false, string? Actor = null, string Source = "manual", string? Reason = null);
public record DraftSetup(List<string>? TeamIds, int? Rounds);
public record DraftPickRequest(string? PlayerId, int? ExpectedPick);
public record DraftControlRequest(string? Action, int? ExpectedPick);
public record DraftPriorityRequest(List<string>? PlayerIds, List<string>? Schools = null, List<string>? Positions = null);
public record DraftCoachPreferences(List<string> PlayerIds, List<string> Schools, List<string> Positions);
public record DraftTurn(int Overall, int Round, int PickInRound, string TeamId);
public record DraftView(string Season, string Division, string Status, List<DraftTeam> Teams, List<DraftTeam> AvailableTeams, List<DraftPlayer> Players, List<DraftPick> Picks, List<string> Priorities, int Rounds, DraftTurn? Current, DraftTurn? Next, string? CoachTeamId, bool CanManage, DateTimeOffset? TurnStartedAt = null, DateTimeOffset? TurnDeadline = null, int? RemainingSeconds = null, int TurnSeconds = 120, DateTimeOffset? ServerTime = null, List<string>? PreferredSchools = null, List<string>? PreferredPositions = null);
public record ImportRowError(int Row, string Message);
public record DraftImportResult(int Imported, List<ImportRowError> Errors);

public class DraftBoardState
{
    public string Season { get; set; } = "";
    public string Division { get; set; } = "";
    public string Status { get; set; } = "setup";
    public List<string> TeamIds { get; set; } = [];
    public List<DraftPick> Picks { get; set; } = [];
    public string RosterImportId { get; set; } = "";
    public int Rounds { get; set; } = 1;
    public int TurnSeconds { get; set; } = 120;
    public DateTimeOffset? TurnStartedAt { get; set; }
    public DateTimeOffset? TurnDeadline { get; set; }
    public long? RemainingMilliseconds { get; set; }
}
