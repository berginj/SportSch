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
    Task<(List<PracticeAssignment> Items, string? ETag)> AssignmentsAsync(string league, string season);
    Task<bool> SaveAssignmentsAsync(string league, string season, List<PracticeAssignment> assignments, string? etag);
}

public sealed class PracticeSignupRepository(TableServiceClient tables) : IPracticeSignupRepository
{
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
        await table.UpsertEntityAsync(new TableEntity(Constants.Pk.PracticePreferences(league, season), Key(preference.Division, preference.TeamId))
        { ["Data"] = JsonSerializer.Serialize(preference) }, TableUpdateMode.Replace);
    }

    public static string Key(string division, string team) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{division.ToUpperInvariant()}|{team.ToUpperInvariant()}")));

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
