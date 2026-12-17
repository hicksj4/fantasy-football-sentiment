using System.Globalization;
using System.Text.Json;
using FantasySentiment.Api.Options;
using Microsoft.Extensions.Options;

namespace FantasySentiment.Api.Providers;

public sealed record NflWeek(int Season, int SeasonType, int Number)
{
    public const string Prefix = "bluesky-nfl-";
    public string Key => $"{Prefix}{Season}-{SeasonType}-{Number:D2}";
    public string Label => $"{Season} {(SeasonType == 3 ? "Postseason " : "")}Week {Number}";

    public static NflWeek Parse(string key)
    {
        if (key.Split('-') is [ "bluesky", "nfl", var year, var stage, var week ]
            && int.TryParse(year, out var season) && season is >= 2000 and <= 9999
            && int.TryParse(stage, out var type) && type is 2 or 3
            && int.TryParse(week, out var number) && number is >= 1 and <= 18)
        {
            var result = new NflWeek(season, type, number);
            if (key == result.Key) return result;
        }

        throw new FileNotFoundException("Invalid NFL week key.");
    }
}

public sealed record GameWindow(DateTimeOffset Kickoff, DateTimeOffset Through,
    string? Home = null, string? Away = null)
{
    public bool Contains(DateTimeOffset timestamp) => timestamp >= Kickoff && timestamp <= Through;
}

public sealed record NflSlate(NflWeek Week, IReadOnlyList<GameWindow> Games, int PostgameMinutes,
    IReadOnlyDictionary<string, string>? TeamNames = null)
{
    private static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    public static DateOnly GameDate(DateTimeOffset time) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time, Eastern).DateTime);
    public bool Contains(DateTimeOffset timestamp) => Games.Any(game => game.Contains(timestamp));

    public IReadOnlySet<string> TeamsAt(DateTimeOffset timestamp) => Games
        .Where(game => game.Contains(timestamp))
        .SelectMany(game => new[] { game.Home, game.Away })
        .OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

    public string Describe(IEnumerable<DateTimeOffset> timestamps, bool partial)
    {
        var times = timestamps.ToArray();
        var days = Games.GroupBy(game => GameDate(game.Kickoff)).OrderBy(day => day.Key).ToList();
        var covered = days.Where(day => day.Any(game => times.Any(game.Contains)))
            .Select(day => day.Key.ToString("MMM d", CultureInfo.InvariantCulture)).ToList();
        var suffix = partial || covered.Count != days.Count ? " (partial)" : "";
        var duration = PostgameMinutes % 60 == 0 ? $"{PostgameMinutes / 60}h" : $"{PostgameMinutes}m";
        return $"Bluesky · {Week.Label} · {string.Join(", ", covered)} · {duration} postgame{suffix}";
    }
}

// ESPN's week rolls over before Thursday kickoff. Find a game that actually started,
// then request its entire NFL week (including games across a calendar-year boundary).
public sealed class NflSchedule(HttpClient http, TimeProvider clock, IOptions<BlueskyOptions> options)
{
    public async Task<NflWeek> LatestAsync(CancellationToken token)
    {
        var today = NflSlate.GameDate(clock.GetUtcNow());
        for (var offset = 0; offset <= 14; offset++)
        {
            var date = today.AddDays(-offset).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var board = await ReadAsync<Scoreboard>($"scoreboard?dates={date}", token);
            var latest = board.Events?.FirstOrDefault(Started);
            if (latest is not null) return latest.NflWeek;
        }

        throw new BlueskyCollectionException("No recent regular-season or postseason NFL game has started.");
    }

    public async Task<NflSlate> LoadAsync(NflWeek week, CancellationToken token)
    {
        var board = await ReadAsync<Scoreboard>(
            $"scoreboard?dates={week.Season}&seasontype={week.SeasonType}&week={week.Number}", token);
        var games = board.Events?.Where(e => Started(e) && e.NflWeek == week).ToList() ?? [];
        if (games.Count == 0)
            throw new BlueskyCollectionException($"No games have started for {week.Label}.");

        var now = clock.GetUtcNow();
        var windows = new List<GameWindow>();
        foreach (var batch in games.Chunk(4))
        {
            windows.AddRange(await Task.WhenAll(batch.Select(game => GetWindowAsync(game, now, token))));
        }

        var names = board.Events!.Where(e => e.Season?.Year == week.Season && e.Week?.Number == week.Number)
            .SelectMany(e => e.Competitions ?? []).SelectMany(c => c.Competitors ?? [])
            .Select(c => c.Team).OfType<Team>()
            .Where(t => !string.IsNullOrWhiteSpace(t.Code) && !string.IsNullOrWhiteSpace(t.Name))
            .DistinctBy(t => t.Code).ToDictionary(t => t.Code!, t => t.Name!);
        return new NflSlate(week, windows, options.Value.PostgameMinutes, names);
    }

    private async Task<GameWindow> GetWindowAsync(Game game, DateTimeOffset now, CancellationToken token)
    {
        var summary = await ReadAsync<Summary>($"summary?event={Uri.EscapeDataString(game.Id)}", token);
        var drives = summary.Drives?.Previous ?? [];
        if (summary.Drives?.Current is { } current) drives.Add(current);
        var plays = drives.SelectMany(d => d.Plays ?? []).ToList();
        var kickoff = plays.FirstOrDefault(p => p.Type?.Text == "Kickoff" && p.Period?.Number is null or 1)?.Wallclock;
        var final = plays.LastOrDefault(p => p.Type?.Text == "End of Game")?.Wallclock;
        if (kickoff is null || kickoff > now || final < kickoff || (game.Status!.Type!.Completed && final is null))
            throw new BlueskyCollectionException($"Missing play times for NFL game {game.Id}. Retry when the play log updates.");

        var through = final?.AddMinutes(options.Value.PostgameMinutes) ?? now;
        string? TeamCode(string side) => game.Competitions?.FirstOrDefault()?.Competitors?
            .FirstOrDefault(c => c.HomeAway == side)?.Team?.Code;
        return new GameWindow(kickoff.Value, through < now ? through : now, TeamCode("home"), TeamCode("away"));
    }

    private static bool Started(Game game) =>
        !string.IsNullOrEmpty(game.Id) && game.Season is { Type: 2 or 3, Year: >= 2000 } && game.Week?.Number > 0
        && game.Status?.Type is { Name: not null } status
        && (status is { State: "post", Completed: true } && status.Name.StartsWith("STATUS_FINAL", StringComparison.Ordinal)
            || status.State == "in" && status.Name is not ("STATUS_SUSPENDED" or "STATUS_DELAYED"));

    private async Task<T> ReadAsync<T>(string path, CancellationToken token)
    {
        try
        {
            return await http.GetFromJsonAsync<T>(path, token) ?? throw new JsonException();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || ex is OperationCanceledException && !token.IsCancellationRequested)
        {
            throw new BlueskyCollectionException("Could not verify NFL game times with ESPN. Retry the collection later.");
        }
    }

    private sealed record Scoreboard(List<Game>? Events);
    private sealed record Game(string Id, Season? Season, Week? Week, Status? Status, List<Competition>? Competitions)
    {
        public NflWeek NflWeek => new(Season!.Year, Season.Type, Week!.Number);
    }
    private sealed record Season(int Year, int Type);
    private sealed record Competition(List<Competitor>? Competitors);
    private sealed record Competitor(string? HomeAway, Team? Team);
    private sealed record Team(string? Abbreviation, string? Name)
    {
        public string? Code => Abbreviation == "WSH" ? "WAS" : Abbreviation;
    }
    private sealed record Week(int Number);
    private sealed record Status(GameStatus? Type);
    private sealed record GameStatus(string Name, string State, bool Completed);
    private sealed record Summary(Drives? Drives);
    private sealed record Drives(List<Drive>? Previous, Drive? Current);
    private sealed record Drive(List<Play>? Plays);
    private sealed record Play(PlayType? Type, Period? Period, DateTimeOffset? Wallclock);
    private sealed record Period(int Number);
    private sealed record PlayType(string? Text);
}
