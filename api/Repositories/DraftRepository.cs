using System.Text.Json;
using Azure;
using Azure.Data.Tables;
using GameSwap.Functions.Models;
using GameSwap.Functions.Storage;

namespace GameSwap.Functions.Repositories;

public interface IDraftRepository
{
    Task<(DraftBoardState State, string? ETag)> GetAsync(string league, string season, string division);
    Task<bool> SaveAsync(string league, string season, string division, DraftBoardState state, string? etag);
    Task<List<DraftPlayer>> PlayersAsync(string league, string importId);
    Task ImportPlayersAsync(string league, string importId, List<DraftPlayer> players);
    Task DeleteImportAsync(string league, string importId);
    Task<List<string>> PrioritiesAsync(string league, string season, string division, string user);
    Task SavePrioritiesAsync(string league, string season, string division, string user, List<string> priorities);
    Task<List<string>> PriorityUsersAsync(string league, string season, string division);
    Task<DraftCoachPreferences> CoachPreferencesAsync(string league, string season, string division, string user);
    Task SaveCoachPreferencesAsync(string league, string season, string division, string user, DraftCoachPreferences preferences);
}

public sealed class DraftRepository(TableServiceClient tables) : IDraftRepository
{
    public async Task<(DraftBoardState State, string? ETag)> GetAsync(string league, string season, string division)
    {
        var table = await TableClients.GetTableAsync(tables, Constants.Tables.DraftBoards);
        try
        {
            var row = (await table.GetEntityAsync<TableEntity>(Constants.Pk.DraftBoards(league, season, division), "board")).Value;
            return (JsonSerializer.Deserialize<DraftBoardState>(row.GetString("Data")!)!, row.ETag.ToString());
        }
        catch (RequestFailedException e) when (e.Status == 404)
        {
            return (new DraftBoardState { Season = season, Division = division }, null);
        }
    }

    public async Task<bool> SaveAsync(string league, string season, string division, DraftBoardState state, string? etag)
    {
        var table = await TableClients.GetTableAsync(tables, Constants.Tables.DraftBoards);
        var row = new TableEntity(Constants.Pk.DraftBoards(league, season, division), "board") { ["Data"] = JsonSerializer.Serialize(state) };
        try
        {
            if (etag is null) await table.AddEntityAsync(row);
            else await table.UpdateEntityAsync(row, new ETag(etag), TableUpdateMode.Replace);
            return true;
        }
        catch (RequestFailedException e) when (e.Status == 409 || e.Status == 412) { return false; }
    }

    public async Task<List<DraftPlayer>> PlayersAsync(string league, string importId)
    {
        if (string.IsNullOrWhiteSpace(importId)) return [];
        var table = await TableClients.GetTableAsync(tables, Constants.Tables.DraftPlayers);
        var result = new List<DraftPlayer>();
        await foreach (var row in table.QueryAsync<TableEntity>(filter: ODataFilterBuilder.PartitionKeyExact(Constants.Pk.DraftPlayers(league, importId))))
            result.Add(JsonSerializer.Deserialize<DraftPlayer>(row.GetString("Data")!)!);
        return result;
    }

    public async Task ImportPlayersAsync(string league, string importId, List<DraftPlayer> players)
    {
        var table = await TableClients.GetTableAsync(tables, Constants.Tables.DraftPlayers);
        foreach (var group in players.Chunk(50))
        {
            var operations = group.Select(player => new TableTransactionAction(TableTransactionActionType.Add,
                new TableEntity(Constants.Pk.DraftPlayers(league, importId), Key(player.PlayerId)) { ["Data"] = JsonSerializer.Serialize(player) }));
            await table.SubmitTransactionAsync(operations);
        }
    }

    public async Task<List<string>> PrioritiesAsync(string league, string season, string division, string user)
        => (await CoachPreferencesAsync(league, season, division, user)).PlayerIds;

    public async Task<DraftCoachPreferences> CoachPreferencesAsync(string league, string season, string division, string user)
    {
        var table = await TableClients.GetTableAsync(tables, Constants.Tables.DraftPriorities);
        try
        {
            var row = (await table.GetEntityAsync<TableEntity>(Constants.Pk.DraftPriorities(league, season, division, user), "rank")).Value;
            var values = new List<string>();
            foreach (var key in row.Keys.Where(k => k == "Data" || (k.StartsWith("Data", StringComparison.Ordinal) && int.TryParse(k[4..], out _))).OrderBy(k => k == "Data" ? 0 : int.Parse(k[4..])))
                values.AddRange(JsonSerializer.Deserialize<List<string>>(row.GetString(key)!)!);
            var schools = row.TryGetValue("Schools", out var schoolValue) ? JsonSerializer.Deserialize<List<string>>((string)schoolValue)! : [];
            var positions = row.TryGetValue("Positions", out var positionValue) ? JsonSerializer.Deserialize<List<string>>((string)positionValue)! : [];
            return new(values, schools, positions);
        }
        catch (RequestFailedException e) when (e.Status == 404) { return new([], [], []); }
    }

    public async Task SavePrioritiesAsync(string league, string season, string division, string user, List<string> priorities)
    {
        var current = await CoachPreferencesAsync(league, season, division, user);
        await SaveCoachPreferencesAsync(league, season, division, user, current with { PlayerIds = priorities });
    }

    public async Task SaveCoachPreferencesAsync(string league, string season, string division, string user, DraftCoachPreferences preferences)
    {
        var table = await TableClients.GetTableAsync(tables, Constants.Tables.DraftPriorities);
        var row = new TableEntity(Constants.Pk.DraftPriorities(league, season, division, user), "rank");
        var index = 0;
        foreach (var group in preferences.PlayerIds.Chunk(200))
            row[index++ == 0 ? "Data" : $"Data{index - 1}"] = JsonSerializer.Serialize(group);
        if (index == 0) row["Data"] = "[]";
        row["Schools"] = JsonSerializer.Serialize(preferences.Schools);
        row["Positions"] = JsonSerializer.Serialize(preferences.Positions);
        await table.UpsertEntityAsync(row, TableUpdateMode.Replace);
    }

    public async Task<List<string>> PriorityUsersAsync(string league, string season, string division)
    {
        var table = await TableClients.GetTableAsync(tables, Constants.Tables.DraftPriorities);
        var prefix = Constants.Pk.DraftPriorities(league, season, division, "");
        var filter = $"PartitionKey ge '{ApiGuards.EscapeOData(prefix)}' and PartitionKey lt '{ApiGuards.EscapeOData(prefix + "\uffff")}'";
        var users = new List<(string User, DateTimeOffset Updated)>();
        await foreach (var row in table.QueryAsync<TableEntity>(filter: filter))
            if (row.PartitionKey.StartsWith(prefix, StringComparison.Ordinal) && row.PartitionKey.Length > prefix.Length)
                users.Add((row.PartitionKey[prefix.Length..], row.Timestamp ?? DateTimeOffset.MinValue));
        return users.OrderByDescending(x => x.Updated).ThenBy(x => x.User, StringComparer.OrdinalIgnoreCase).Select(x => x.User).ToList();
    }

    public async Task DeleteImportAsync(string league, string importId)
    {
        if (string.IsNullOrWhiteSpace(importId)) return;
        var table = await TableClients.GetTableAsync(tables, Constants.Tables.DraftPlayers);
        var rows = new List<TableEntity>();
        await foreach (var row in table.QueryAsync<TableEntity>(filter: ODataFilterBuilder.PartitionKeyExact(Constants.Pk.DraftPlayers(league, importId)))) rows.Add(row);
        foreach (var group in rows.Chunk(50))
            await table.SubmitTransactionAsync(group.Select(row => new TableTransactionAction(TableTransactionActionType.Delete, row)));
    }

    public static string Key(string value) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value.ToUpperInvariant())));
}
