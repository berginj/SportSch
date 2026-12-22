using System.Text.Json;
using Azure;
using Azure.Data.Tables;
using GameSwap.Functions.Models;
using GameSwap.Functions.Storage;

namespace GameSwap.Functions.Repositories;

public interface IPracticeSignupRepository
{
    Task<List<PracticePreference>> ListAsync(string league, string season);
    Task SaveAsync(string league, string season, PracticePreference preference);
    Task DeleteAsync(string league, string season, PracticePreference preference);
    Task<List<PredictedPracticeAllocation>> AllocationsAsync(string league);
    Task<(List<PracticeAssignment> Items, string? ETag)> AssignmentsAsync(string league, string season);
    Task<bool> SaveAssignmentsAsync(string league, string season, List<PracticeAssignment> assignments, string? etag);
}

public sealed class PracticeSignupRepository(TableServiceClient tables) : IPracticeSignupRepository
{
    public async Task<List<PredictedPracticeAllocation>> AllocationsAsync(string league)
    {
        var table = await TableClients.GetTableAsync(tables, Constants.Tables.FieldAvailabilityAllocations);
        var prefix = $"ALLOC|{league}|";
        var filter = $"PartitionKey ge '{ApiGuards.EscapeOData(prefix)}' and PartitionKey lt '{ApiGuards.EscapeOData(prefix + "\uffff")}'";
        var result = new List<PredictedPracticeAllocation>();
        await foreach (var row in table.QueryAsync<TableEntity>(filter: filter))
        {
            if ((row.GetBoolean("IsActive") ?? true) && (row.GetString("SlotType") ?? "").Equals("practice", StringComparison.OrdinalIgnoreCase))
            {
                var division = row.GetString("Division") ?? "";
                if (division == "" || division.Equals("LEAGUE", StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(new(row.GetString("FieldKey") ?? "", division, row.GetString("StartsOn") ?? "", row.GetString("EndsOn") ?? "", row.GetString("DaysOfWeek") ?? "", row.GetString("StartTimeLocal") ?? "", row.GetString("EndTimeLocal") ?? ""));
            }
        }
        return result;
    }
    public async Task<List<PracticePreference>> ListAsync(string league, string season)
    {
        var table = await TableClients.GetTableAsync(tables, Constants.Tables.PracticePreferences);
        var result = new List<PracticePreference>();
        await foreach (var row in table.QueryAsync<TableEntity>(filter: ODataFilterBuilder.PartitionKeyExact(Constants.Pk.PracticePreferences(league, season))))
            if (row.RowKey != "assignments") result.Add(JsonSerializer.Deserialize<PracticePreference>(row.GetString("Data")!)!);
        return result;
    }

    public async Task SaveAsync(string league, string season, PracticePreference preference)
    {
        var table = await TableClients.GetTableAsync(tables, Constants.Tables.PracticePreferences);
        await table.UpsertEntityAsync(new TableEntity(Constants.Pk.PracticePreferences(league, season), Key(preference.Division, preference.TeamId, preference.CoachUserId))
        { ["Data"] = JsonSerializer.Serialize(preference) }, TableUpdateMode.Replace);
    }

    public async Task DeleteAsync(string league, string season, PracticePreference preference)
    {
        var table = await TableClients.GetTableAsync(tables, Constants.Tables.PracticePreferences);
        try { await table.DeleteEntityAsync(Constants.Pk.PracticePreferences(league, season), Key(preference.Division, preference.TeamId, preference.CoachUserId)); }
        catch (RequestFailedException e) when (e.Status == 404) { }
    }

    public static string Key(string division, string team, string? coach = null) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{division.ToUpperInvariant()}|{(string.IsNullOrWhiteSpace(team) ? $"coach:{coach}" : team).ToUpperInvariant()}")));

    public async Task<(List<PracticeAssignment> Items, string? ETag)> AssignmentsAsync(string league, string season)
    {
        var table = await TableClients.GetTableAsync(tables, Constants.Tables.PracticePreferences);
        try
        {
            var row = (await table.GetEntityAsync<TableEntity>(Constants.Pk.PracticePreferences(league, season), "assignments")).Value;
            return (JsonSerializer.Deserialize<List<PracticeAssignment>>(row.GetString("Data")!)!, row.ETag.ToString());
        }
        catch (RequestFailedException e) when (e.Status == 404) { return ([], null); }
    }

    public async Task<bool> SaveAssignmentsAsync(string league, string season, List<PracticeAssignment> assignments, string? etag)
    {
        var table = await TableClients.GetTableAsync(tables, Constants.Tables.PracticePreferences);
        var row = new TableEntity(Constants.Pk.PracticePreferences(league, season), "assignments") { ["Data"] = JsonSerializer.Serialize(assignments) };
        try
        {
            if (etag is null) await table.AddEntityAsync(row);
            else await table.UpdateEntityAsync(row, new ETag(etag), TableUpdateMode.Replace);
            return true;
        }
        catch (RequestFailedException e) when (e.Status == 409 || e.Status == 412) { return false; }
    }
}
