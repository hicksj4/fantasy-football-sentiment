using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using FantasySentiment.Api.Data;
using FantasySentiment.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace FantasySentiment.Api.Providers;

public sealed record SleeperTrend([property: JsonPropertyName("player_id")] string PlayerId, long Count);
public sealed record TrendCount(long Count, int Rank);
public sealed record PlayerTrends(TrendCount? Adds, TrendCount? Drops);
public sealed record SleeperTrends(DateTimeOffset AsOf, int? AddListSize, int? DropListSize,
    Dictionary<int, PlayerTrends> Players);

public sealed class SleeperService(IHttpClientFactory clients, IWebHostEnvironment environment,
    TimeProvider clock, ILogger<SleeperService> logger)
{
    private readonly SemaphoreSlim _directoryLock = new(1);
    private readonly SemaphoreSlim _trendLock = new(1);
    private TrendLists? _trends;
    private record TrendLists(DateTimeOffset At, SleeperTrend[]? Adds, SleeperTrend[]? Drops);
    private sealed record RosterPlayer([property: JsonPropertyName("full_name")] string? Name,
        string? Team, string? Position, bool Active);

    public async Task<SleeperTrends> TrendsAsync(FantasySentimentDbContext db, CancellationToken token)
    {
        TrendLists lists;
        await _trendLock.WaitAsync(token);
        try
        {
            var now = clock.GetUtcNow();
            if (_trends is null || now - _trends.At >= TimeSpan.FromMinutes(15))
            {
                var adds = FetchAsync<SleeperTrend[]>("trending/add?lookback_hours=24&limit=100", token);
                var drops = FetchAsync<SleeperTrend[]>("trending/drop?lookback_hours=24&limit=100", token);
                await Task.WhenAll(adds, drops);
                _trends = new TrendLists(now, await adds, await drops);
            }
            lists = _trends;
        }
        finally { _trendLock.Release(); }

        var ids = await db.Players.AsNoTracking().Where(p => p.SleeperId != null)
            .Select(p => new { p.Id, p.SleeperId }).ToListAsync(token);
        var added = Ranks(lists.Adds);
        var dropped = Ranks(lists.Drops);
        return new SleeperTrends(lists.At, lists.Adds?.Length, lists.Drops?.Length,
            ids.ToDictionary(p => p.Id, p => new PlayerTrends(
                added.GetValueOrDefault(p.SleeperId!), dropped.GetValueOrDefault(p.SleeperId!))));
    }

    private static Dictionary<string, TrendCount> Ranks(SleeperTrend[]? rows)
    {
        var result = new Dictionary<string, TrendCount>();
        foreach (var row in (rows ?? []).OrderByDescending(r => r.Count))
            if (!string.IsNullOrEmpty(row.PlayerId) && row.Count >= 0)
                result.TryAdd(row.PlayerId, new TrendCount(row.Count, result.Count + 1));
        return result;
    }

    // Keep the curated aliases and stable local IDs. A new roster entry is eligible
    // for full-name matches, but does not implicitly authorize a new nickname.
    public async Task SyncPlayersAsync(FantasySentimentDbContext db, CancellationToken token)
    {
        var directory = await DirectoryAsync(token);
        if (directory.Count == 0) return;

        var players = await db.Players.Include(p => p.Aliases).ToListAsync(token);
        var byId = players.Where(p => p.SleeperId != null).ToDictionary(p => p.SleeperId!);
        var byName = players.SelectMany(p => p.Aliases.Select(a => a.Alias).Append(p.Name)
                .Where(name => name.Contains(' ')).Select(name => (Key: Identity(name, p.Position), Player: p)))
            .ToLookup(x => x.Key, x => x.Player);
        var entries = directory.Where(e => e.Value is { Active: true, Position: "QB" or "RB" or "WR" or "TE" or "K",
            Name.Length: > 2 and <= 160 } && e.Key.Length is > 0 and <= 32 && e.Value.Team?.Length is not > 8);
        foreach (var group in entries.GroupBy(e => Identity(e.Value.Name!, e.Value.Position!)))
        {
            var rostered = group.Where(e => !string.IsNullOrEmpty(e.Value.Team)).ToList();
            if (rostered.Count > 1 || rostered.Count == 0 && group.Count() != 1) continue;
            var (id, entry) = rostered.Count == 1 ? rostered[0] : group.Single();
            if (!byId.TryGetValue(id, out var player))
            {
                var local = byName[group.Key].Distinct().ToList();
                if (local.Count > 1 || local.FirstOrDefault()?.SleeperId != null) continue;
                player = local.SingleOrDefault();
                if (player is null)
                {
                    if (string.IsNullOrEmpty(entry.Team)) continue;
                    player = new Player { Name = entry.Name!, Position = entry.Position!, Team = entry.Team!,
                        ExternalId = "sleeper:" + id };
                    db.Players.Add(player);
                }
                player.SleeperId = id;
            }
            player.Team = string.IsNullOrEmpty(entry.Team) ? "FA" : entry.Team;
            player.IsActive = player.Team != "FA" || player.ExternalId?.StartsWith("sleeper:") != true;
        }
        await db.SaveChangesAsync(token);
    }

    private static string Identity(string name, string position)
    {
        var stem = Regex.Replace(name, @"\s+(?:Jr\.?|Sr\.?|II|III|IV)$", "", RegexOptions.IgnoreCase);
        return position + "-" + Regex.Replace(stem.ToLowerInvariant(), "[^a-z0-9]", "");
    }

    private async Task<Dictionary<string, RosterPlayer>> DirectoryAsync(CancellationToken token)
    {
        // Persist a small directory across app restarts. Sleeper requests at most one roster call per day.
        var path = Path.Combine(environment.ContentRootPath, "artifacts", "sleeper", "players.json");
        await _directoryLock.WaitAsync(token);
        Dictionary<string, RosterPlayer>? previous = null;
        try
        {
            if (File.Exists(path))
            {
                try
                {
                    previous = JsonSerializer.Deserialize<Dictionary<string, RosterPlayer>>(await File.ReadAllTextAsync(path, token));
                    if (previous?.Count > 0 && File.GetLastWriteTimeUtc(path) > clock.GetUtcNow().UtcDateTime.AddDays(-1))
                        return previous;
                }
                catch (JsonException) { logger.LogWarning("Rebuilding invalid Sleeper directory cache."); }
            }
            var current = await FetchAsync<Dictionary<string, RosterPlayer>>("", token);
            if (current is not { Count: > 0 }) return previous ?? [];
            var roster = current.Where(e => e.Value is { Active: true, Position: "QB" or "RB" or "WR" or "TE" or "K" })
                .ToDictionary();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(roster), token);
            File.Move(path + ".tmp", path, overwrite: true);
            return roster;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not cache the Sleeper directory. Keeping known players.");
            return previous ?? [];
        }
        finally { _directoryLock.Release(); }
    }

    private async Task<T?> FetchAsync<T>(string path, CancellationToken token) where T : class
    {
        try
        {
            using var client = clients.CreateClient("Sleeper");
            var url = "players/nfl" + (path == "" ? "" : "/" + path);
            return await client.GetFromJsonAsync<T>(url, token);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || ex is OperationCanceledException && !token.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Sleeper data unavailable for {Path}.", path);
            return null;
        }
    }
}
