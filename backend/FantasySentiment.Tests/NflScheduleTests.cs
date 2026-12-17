using System.Net;
using System.Net.Http.Json;
using FantasySentiment.Api.Options;
using FantasySentiment.Api.Providers;
using Microsoft.Extensions.Options;

namespace FantasySentiment.Tests;

public sealed class NflScheduleTests
{
    private static readonly NflWeek Week = new(2026, 2, 14);
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-17T02:00:00Z");

    [Fact]
    public async Task DefaultsToThreeHoursAndUsesScoreboardTeamsOnlyInsideTheGameWindow()
    {
        var options = new BlueskyOptions();
        var schedule = Schedule(q => q == "?event=thu"
            ? Summary("2026-12-11T01:16:08Z", "2026-12-11T04:18:53Z")
            : Board(Game("thu")), options.PostgameMinutes);
        var slate = await schedule.LoadAsync(Week, default);
        var end = DateTimeOffset.Parse("2026-12-11T07:18:53Z");
        Assert.Equal(180, slate.PostgameMinutes);
        Assert.True(slate.TeamsAt(end).SetEquals(["GB", "WAS"]));
        Assert.Empty(slate.TeamsAt(end.AddSeconds(1)));
        Assert.Empty(slate.TeamsAt(end.AddHours(-7)));
    }

    [Fact]
    public async Task UsesEasternGameDateAndMostRecentStartedWeekBetweenSlates()
    {
        var days = new List<string>();
        var schedule = Schedule(query =>
        {
            days.Add(query);
            return query switch
            {
                "?dates=20261216" => Board(Game("future", "pre", "STATUS_SCHEDULED", 15)),
                "?dates=20261215" => Board(),
                "?dates=20261214" => Board(Game("monday")),
                _ => throw new InvalidOperationException(query)
            };
        });

        Assert.Equal(Week, await schedule.LatestAsync(default));
        Assert.Equal(3, days.Count);
        Assert.Equal(Week, NflWeek.Parse(Week.Key));
    }

    [Fact]
    public async Task UsesActualKickoffThroughTwoHoursAfterFinalAcrossMidnightAndOvertime()
    {
        var schedule = Schedule(query => query switch
        {
            "?dates=2026&seasontype=2&week=14" => Board(Game("thu"), Game("sun"), Game("mon"),
                Game("canceled", "post", "STATUS_CANCELED"), Game("future", "pre", "STATUS_SCHEDULED")),
            "?event=thu" => Summary("2026-12-11T01:16:08Z", "2026-12-11T04:18:53Z"),
            "?event=sun" => Summary("2026-12-13T18:02:28Z", "2026-12-13T22:26:00Z"),
            "?event=mon" => Summary("2026-12-15T01:15:52Z", "2026-12-15T04:06:56Z"),
            _ => throw new InvalidOperationException(query)
        });
        var slate = await schedule.LoadAsync(Week, default);
        Assert.Equal(3, slate.Games.Count);
        Assert.False(slate.Contains(DateTimeOffset.Parse("2026-12-10T20:16:07-05:00")));
        Assert.True(slate.Contains(DateTimeOffset.Parse("2026-12-10T20:16:08-05:00")));
        Assert.True(slate.Contains(DateTimeOffset.Parse("2026-12-11T01:18:53-05:00")));
        Assert.False(slate.Contains(DateTimeOffset.Parse("2026-12-11T01:18:54-05:00")));
        Assert.False(slate.Contains(DateTimeOffset.Parse("2026-12-12T22:00:00Z")));
        Assert.False(slate.Contains(DateTimeOffset.Parse("2026-12-13T17:00:00Z")));
        Assert.True(slate.Contains(DateTimeOffset.Parse("2026-12-14T00:25:59Z")));
        Assert.False(slate.Contains(DateTimeOffset.Parse("2026-12-14T15:00:00Z")));
        Assert.True(slate.Contains(DateTimeOffset.Parse("2026-12-15T06:06:56Z")));
        Assert.False(slate.Contains(Now));
    }

    [Fact]
    public async Task AcceptsNonstandardSaturdayGamesAndPreservesGaps()
    {
        var schedule = Schedule(query => query switch
        {
            "?event=early" => Summary("2026-12-12T16:15:00Z", "2026-12-12T19:30:00Z"),
            "?event=late" => Summary("2026-12-12T23:00:00Z", "2026-12-13T02:30:00Z"),
            _ => Board(Game("early"), Game("late"))
        }, 30);
        var slate = await schedule.LoadAsync(Week, default);
        Assert.True(slate.Contains(DateTimeOffset.Parse("2026-12-12T20:00:00Z")));
        Assert.False(slate.Contains(DateTimeOffset.Parse("2026-12-12T20:00:01Z")));
        Assert.True(slate.Contains(DateTimeOffset.Parse("2026-12-13T03:00:00Z")));
    }

    [Fact]
    public async Task LiveFirstDriveStopsAtCollectionTime()
    {
        var schedule = Schedule(query => query == "?event=live"
            ? new { drives = new { current = new { plays = new[] { Play("Kickoff", "2026-12-17T01:30:00Z") } } } }
            : Board(Game("live", "in", "STATUS_IN_PROGRESS")));
        var slate = await schedule.LoadAsync(Week, default);
        Assert.True(slate.Contains(Now));
        Assert.False(slate.Contains(Now.AddSeconds(1)));
    }

    [Fact]
    public async Task DoesNotMistakeASecondHalfKickoffForTheStart()
    {
        var plays = new object[]
        {
            new { type = new { text = "Kickoff" }, period = new { number = 3 }, wallclock = "2026-12-11T03:10:00Z" },
            Play("End of Game", "2026-12-11T04:18:53Z")
        };
        var schedule = Schedule(query => query == "?event=missing"
            ? new { drives = new { previous = new[] { new { plays } } } } : Board(Game("missing")));
        await Assert.ThrowsAsync<BlueskyCollectionException>(() => schedule.LoadAsync(Week, default));
    }

    [Fact]
    public async Task RejectsMissingFinalInsteadOfIncludingTheRestOfTheDay()
    {
        var schedule = Schedule(query => query == "?event=missing"
            ? Summary("2026-12-11T01:16:08Z", null) : Board(Game("missing")));
        await Assert.ThrowsAsync<BlueskyCollectionException>(() => schedule.LoadAsync(Week, default));
    }

    [Fact]
    public async Task ScheduleFailureOrNoStartedGameDoesNotEnableRollingCollection()
    {
        var unavailable = Schedule(_ => throw new HttpRequestException());
        await Assert.ThrowsAsync<BlueskyCollectionException>(() => unavailable.LatestAsync(default));
        var future = Schedule(_ => Board(Game("future", "pre", "STATUS_SCHEDULED")));
        await Assert.ThrowsAsync<BlueskyCollectionException>(() => future.LoadAsync(Week, default));
        await Assert.ThrowsAsync<BlueskyCollectionException>(() => future.LatestAsync(default));
    }

    private static object Game(string id, string state = "post", string name = "STATUS_FINAL", int number = 14) =>
        new { id, season = new { year = 2026, type = 2 }, week = new { number },
            competitions = new[] { new { competitors = new[]
            {
                new { homeAway = "home", team = new { abbreviation = "GB" } },
                new { homeAway = "away", team = new { abbreviation = "WSH" } }
            } } },
            status = new { type = new { state, name, completed = state == "post" } } };

    private static object Board(params object[] events) => new { events };
    private static object Play(string text, string? wallclock) => new { type = new { text }, wallclock };
    private static object Summary(string start, string? end) => new
    {
        drives = new { previous = new[] { new { plays = new[] { Play("Kickoff", start), Play("End of Game", end) } } } }
    };

    private static NflSchedule Schedule(Func<string, object> respond, int minutes = 120) =>
        new(new HttpClient(new Handler(respond)) { BaseAddress = new Uri("https://example.test/nfl/") },
            new Clock(), Options.Create(new BlueskyOptions { PostgameMinutes = minutes }));

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Handler(Func<string, object> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(respond(request.RequestUri!.Query))
            });
    }
}
