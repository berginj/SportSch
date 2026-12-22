namespace GameSwap.Functions.Models;

public record PracticePreferenceOption(string Id, string FieldId, string FieldName, string Date, string StartTime, string EndTime, string Division, string? EndsOn = null, bool RecursWeekly = false, string? StartsOn = null);
public record PracticePreference(string TeamId, string TeamName, string Division, List<string> OptionIds, DateTimeOffset UpdatedAt, string? CoachUserId = null, string? CoachName = null);
public record PracticePreferenceSave(List<string>? OptionIds);
public record PracticePreferenceView(string SeasonLabel, List<string> Seasons, string Division, string TeamId, string? Source, DateTimeOffset? AsOf, List<PracticePreferenceOption> Options, List<string> OptionIds, List<PracticePreference> Teams, List<PracticeConflict> Conflicts, List<PracticeAssignment> Assignments, bool Predicted = false, List<string>? Divisions = null);
public record PracticeConflict(string OptionId, List<string> TeamIds);
public record PredictedPracticeAllocation(string FieldKey, string Division, string StartsOn, string EndsOn, string DaysOfWeek, string StartTime, string EndTime);
public record PracticeAssignment(string OptionId, string TeamId, string Division, string AssignedBy, DateTimeOffset AssignedAt);
public record PracticeAssignmentRequest(string? TeamId, string? Division, string? OptionId, bool Remove = false);
public record DraftPlayer(string PlayerId, string Name, int? Rank, string? School = null, string? Position = null, string? Grade = null, bool Evaluated = false, int? EvaluationRank = null, string? Tier = null, string? UnavailableNight = null, string? SiblingGroup = null, string? CoachChildOfTeam = null);
public record DraftTeam(string TeamId, string Name);
public record DraftPick(int Overall, int Round, int PickInRound, string TeamId, string? PlayerId, DateTimeOffset PickedAt, bool Skipped = false, string? Actor = null, string Source = "manual", string? Reason = null, string? SiblingOf = null);
public record DraftSetup(List<string>? TeamIds, int? Rounds, DraftRules? Rules = null);
public record DraftRules(int? TurnSeconds = 120, int? FirstRoundSeconds = 180, bool AutoRounds = false, bool GradeBalance = true, bool EvaluationGate = true, Dictionary<string,int>? TierCaps = null, int? PlacementRound = 1, bool PlacementByTier = false, bool AllowAssistantChild = false, Dictionary<string,int>? TierRounds = null);
public record DraftPlacementRequest(string? TeamId, string? PlayerId, string? Reason, int? Round = null, string? Role = "head");
public record DraftAudit(string Action, string Actor, string Reason, DateTimeOffset At, List<string>? TeamIds = null, string? PlayerId = null);
public record DraftPickRequest(string? PlayerId, int? ExpectedPick);
public record DraftControlRequest(string? Action, int? ExpectedPick = null, string? Reason = null);
public record DraftPriorityRequest(List<string>? PlayerIds, List<string>? Schools = null, List<string>? Positions = null);
public record DraftCoachPreferences(List<string> PlayerIds, List<string> Schools, List<string> Positions);
public record DraftTurn(int Overall, int Round, int PickInRound, string TeamId);
public record DraftView(string Season, string Division, string Status, List<DraftTeam> Teams, List<DraftTeam> AvailableTeams, List<DraftPlayer> Players, List<DraftPick> Picks, List<string> Priorities, int Rounds, DraftTurn? Current, DraftTurn? Next, string? CoachTeamId, bool CanManage, DateTimeOffset? TurnStartedAt = null, DateTimeOffset? TurnDeadline = null, int? RemainingSeconds = null, int TurnSeconds = 120, DateTimeOffset? ServerTime = null, List<string>? PreferredSchools = null, List<string>? PreferredPositions = null, DraftRules? Rules = null, Dictionary<string,int>? GradeCounts = null, Dictionary<string,int>? GradeCaps = null, Dictionary<string,string>? PracticeNights = null, List<DraftAudit>? Audit = null);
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
    public DraftRules Rules { get; set; } = new();
    public List<DraftAudit> Audit { get; set; } = [];
}
