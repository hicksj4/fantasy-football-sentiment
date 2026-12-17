using System.Net;
using System.Net.Http.Json;
using FantasySentiment.Api.Data;
using FantasySentiment.Api.Domain;
using FantasySentiment.Api.Options;
using FantasySentiment.Api.Providers;
using FantasySentiment.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FantasySentiment.Tests;

public sealed class SnapshotProcessingTests
{
    [Fact]
    public async Task JsonSnapshotSource_ParsesValidFixture()
    {
        using var fixture = await SnapshotFixtureDirectory.CreateAsync(
            "parse-test",
            """
            {
              "key": "parse-test",
              "name": "Parse Test",
              "season": 2026,
              "week": 4,
              "posts": [
                {
                  "sourceId": "post-a",
                  "feedName": "minnesotavikings",
                  "title": "Thread A",
                  "createdAt": "2026-09-20T17:00:00Z",
                  "comments": [
                    {
                      "sourceId": "comment-a",
                      "parentSourceId": null,
                      "createdAt": "2026-09-20T17:01:00Z",
                      "likeCount": 5,
                      "body": "CMC is elite."
                    }
                  ]
                }
              ]
            }
            """);

        var source = CreateJsonSource(fixture.Root);
        var snapshot = await source.LoadAsync("parse-test", CancellationToken.None);

        Assert.Equal("parse-test", snapshot.Key);
        Assert.Single(snapshot.Posts);
        Assert.Equal("minnesotavikings", snapshot.Posts[0].FeedName);
        Assert.Single(snapshot.Posts[0].Comments);
    }

    [Fact]
    public async Task JsonSnapshotSource_RejectsDuplicateCommentIds()
    {
        using var fixture = await SnapshotFixtureDirectory.CreateAsync(
            "bad-duplicates",
            """
            {
              "key": "bad-duplicates",
              "name": "Bad Duplicates",
              "season": 2026,
              "week": 4,
              "posts": [
                {
                  "sourceId": "post-a",
                  "title": "Thread A",
                  "createdAt": "2026-09-20T17:00:00Z",
                  "comments": [
                    { "sourceId": "dup", "parentSourceId": null, "createdAt": "2026-09-20T17:01:00Z", "likeCount": 1, "body": "CMC is elite." },
                    { "sourceId": "dup", "parentSourceId": null, "createdAt": "2026-09-20T17:02:00Z", "likeCount": 1, "body": "Jefferson is washed." }
                  ]
                }
              ]
            }
            """);

        var source = CreateJsonSource(fixture.Root);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => source.LoadAsync("bad-duplicates", CancellationToken.None));

        Assert.Contains("Duplicate comment sourceId", error.Message);
    }

    [Fact]
    public async Task JsonSnapshotSource_RejectsMissingParents()
    {
        using var fixture = await SnapshotFixtureDirectory.CreateAsync(
            "bad-parent",
            """
            {
              "key": "bad-parent",
              "name": "Bad Parent",
              "season": 2026,
              "week": 4,
              "posts": [
                {
                  "sourceId": "post-a",
                  "title": "Thread A",
                  "createdAt": "2026-09-20T17:00:00Z",
                  "comments": [
                    { "sourceId": "comment-a", "parentSourceId": "missing", "createdAt": "2026-09-20T17:01:00Z", "likeCount": 1, "body": "CMC is elite." }
                  ]
                }
              ]
            }
            """);

        var source = CreateJsonSource(fixture.Root);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => source.LoadAsync("bad-parent", CancellationToken.None));

        Assert.Contains("references parent", error.Message);
    }

    [Fact]
    public async Task SnapshotProcessing_IsIdempotent()
    {
        await using var db = CreateDb();
        SeedPlayers(db);
        var processor = CreateProcessor(db, StandardSource());

        await processor.ProcessAsync("2026-week-4", skipIfProcessed: false, CancellationToken.None);
        await processor.ProcessAsync("2026-week-4", skipIfProcessed: false, CancellationToken.None);

        Assert.Equal(1, await db.AnalysisSnapshots.CountAsync());
        Assert.Equal(3, await db.DiscussionThreads.CountAsync(post => post.SnapshotId != null));
        Assert.Equal(9, await db.DiscussionComments.CountAsync());
        Assert.Equal(9, await db.PlayerMentions.CountAsync());
        Assert.Equal(4, await db.SnapshotPlayerAggregates.CountAsync());
    }

    [Fact]
    public async Task SnapshotProcessing_ReprocessesWhenProcessedSnapshotDataIsMissing()
    {
        await using var db = CreateDb();
        SeedPlayers(db);
        var processor = CreateProcessor(db, StandardSource());

        await processor.ProcessAsync("2026-week-4", skipIfProcessed: false, CancellationToken.None);

        db.SnapshotPlayerAggregates.RemoveRange(db.SnapshotPlayerAggregates);
        db.PlayerMentions.RemoveRange(db.PlayerMentions);
        db.DiscussionComments.RemoveRange(db.DiscussionComments);
        db.DiscussionThreads.RemoveRange(db.DiscussionThreads);
        await db.SaveChangesAsync();

        var staleSnapshot = await db.AnalysisSnapshots.SingleAsync();
        Assert.Equal(AnalysisSnapshotStatuses.Processed, staleSnapshot.Status);
        Assert.Equal(9, staleSnapshot.TotalComments);
        Assert.Empty(db.DiscussionComments);
        Assert.Empty(db.PlayerMentions);
        Assert.Empty(db.SnapshotPlayerAggregates);

        await processor.ProcessAsync("2026-week-4", skipIfProcessed: true, CancellationToken.None);

        Assert.Equal(1, await db.AnalysisSnapshots.CountAsync());
        Assert.Equal(3, await db.DiscussionThreads.CountAsync(post => post.SnapshotId == staleSnapshot.Id));
        Assert.Equal(9, await db.DiscussionComments.CountAsync(comment => comment.Post.SnapshotId == staleSnapshot.Id));
        Assert.Equal(9, await db.PlayerMentions.CountAsync(mention => mention.SnapshotId == staleSnapshot.Id));
        Assert.Equal(4, await db.SnapshotPlayerAggregates.CountAsync(aggregate => aggregate.SnapshotId == staleSnapshot.Id));
    }

    [Fact]
    public async Task SnapshotProcessing_AggregatesThreeSourcePostsIntoOneSnapshot()
    {
        await using var db = CreateDb();
        SeedPlayers(db);
        var processor = CreateProcessor(db, StandardSource());

        var snapshot = await processor.ProcessAsync("2026-week-4", skipIfProcessed: false, CancellationToken.None);

        Assert.Equal(3, snapshot.TotalPosts);
        Assert.Equal(9, snapshot.TotalComments);
        Assert.Equal(9, snapshot.TotalPlayerMentions);
        Assert.Equal(4, snapshot.UniquePlayersMentioned);
        Assert.Equal(AnalysisSnapshotStatuses.Processed, snapshot.Status);
    }

    [Fact]
    public async Task BlueskyReadsUseLatestGameWeekAndKeepOldRollingSampleOutOfResults()
    {
        await using var db = CreateDb();
        var query = CreateQuery(db, defaultSnapshotKey: "bluesky");
        AnalysisSnapshot Sample(string key, int week) => new()
        {
            Key = key, Name = key, Season = 2026, Week = week,
            Status = AnalysisSnapshotStatuses.Processed
        };
        var rolling = Sample("bluesky", 51);
        db.AnalysisSnapshots.Add(rolling);
        db.PlayerMentions.Add(new PlayerMention { Snapshot = rolling, SentimentCategory = "Neutral", Intent = "None" });
        await db.SaveChangesAsync();
        Assert.Empty(await db.AnalyticsMentions.ToListAsync());
        Assert.Single(await db.PlayerMentions.ToListAsync());
        Assert.Null(await query.GetSnapshotAsync("latest", default));
        Assert.Null(await query.GetSnapshotAsync("bluesky", default));
        db.AnalysisSnapshots.AddRange(Sample("bluesky-nfl-2026-2-14", 14), Sample("bluesky-nfl-2026-2-09", 9));
        await db.SaveChangesAsync();
        Assert.Equal(14, (await query.GetSnapshotAsync("bluesky", default))?.Week);
        Assert.Equal(14, (await query.GetSnapshotAsync("latest", default))?.Week);
        Assert.Equal(9, (await query.GetSnapshotAsync("bluesky-nfl-2026-2-09", default))?.Week);
        Assert.Equal(2, (await query.GetSnapshotsAsync(default)).Count);
        Assert.Equal(3, await db.AnalysisSnapshots.CountAsync());
    }

    [Fact]
    public async Task SnapshotQuery_LatestPrefersConfiguredDefaultSnapshot()
    {
        await using var db = CreateDb();
        db.AnalysisSnapshots.AddRange(
            new AnalysisSnapshot
            {
                Key = "2026-week-4",
                Name = "Synthetic Week 4",
                Season = 2026,
                Week = 4,
                Status = AnalysisSnapshotStatuses.Processed,
                ProcessedAt = DateTimeOffset.UtcNow
            },
            new AnalysisSnapshot
            {
                Key = "test-snapshot",
                Name = "Test Snapshot",
                Season = 2026,
                Week = 2,
                Status = AnalysisSnapshotStatuses.Processed,
                ProcessedAt = DateTimeOffset.UtcNow
            });
        await db.SaveChangesAsync();
        var query = CreateQuery(db, defaultSnapshotKey: "test-snapshot");

        var snapshot = await query.GetSnapshotAsync("latest", CancellationToken.None);

        Assert.NotNull(snapshot);
        Assert.Equal("test-snapshot", snapshot.Key);
    }

    [Fact]
    public async Task SnapshotProcessing_PlayerMentionsAcrossThreadsAggregateTogether()
    {
        await using var db = CreateDb();
        SeedPlayers(db);
        var processor = CreateProcessor(db, StandardSource());

        await processor.ProcessAsync("2026-week-4", skipIfProcessed: false, CancellationToken.None);

        var london = await AggregateForAsync(db, "Drake London");
        Assert.Equal(3, london.MentionCount);
        Assert.True(london.PositiveImpact > 0);
        Assert.True(london.DiscussionShare > 0);
    }

    [Fact]
    public async Task SnapshotProcessing_UsesLikeWeightingAcrossSnapshot()
    {
        await using var db = CreateDb();
        SeedPlayers(db);
        var processor = CreateProcessor(db, StandardSource());

        await processor.ProcessAsync("2026-week-4", skipIfProcessed: false, CancellationToken.None);

        var jefferson = await AggregateForAsync(db, "Justin Jefferson");
        Assert.True(jefferson.TotalLikeWeight < jefferson.TotalLikes);
        Assert.True(jefferson.CommunitySentimentScore < jefferson.SentimentScore);
    }

    [Fact]
    public async Task RankingsDiscountSingleCommentsSymmetricallyAndKeepTheRawMean()
    {
        await using var db = CreateDb();
        SeedPlayers(db);
        await CreateProcessor(db, StandardSource()).ProcessAsync("2026-week-4", false, default);
        var row = (await CreateQuery(db).GetPlayersAsync("2026-week-4", default)).First();
        var one = row with { Sentiment = 0.956, ScoredMentionCount = 1, HasScoredSentiment = true };
        var seven = row with { Sentiment = 0.688, ScoredMentionCount = 7, HasScoredSentiment = true };
        Assert.True(seven.RankingScore > one.RankingScore);
        Assert.Equal(0.688, seven.Sentiment);
        Assert.Equal(0.40133, seven.RankingScore, 5);
        Assert.True((seven with { Sentiment = -0.688 }).RankingScore < (one with { Sentiment = -0.956 }).RankingScore);
        Assert.Equal(one.RankingScore, (one with { Mentions = 500, TotalLikes = 10000 }).RankingScore);
        Assert.Equal(0, (seven with { HasScoredSentiment = false }).RankingScore);
    }

    [Fact]
    public async Task RescoringPreservesEvidenceAndRejectsChangedGameWindows()
    {
        await using var db = CreateDb();
        SeedPlayers(db);
        var time = DateTimeOffset.Parse("2026-12-13T18:00:00Z");
        var slate = new NflSlate(new NflWeek(2026, 2, 14), [new GameWindow(time, time.AddHours(6))], 180);
        var source = new SnapshotSourceData(slate.Week.Key, "Game reactions", 2026, 14,
            [new SnapshotSourcePost("thread", "Bluesky conversation", time, [
                new("p", null, time, 5, "Drake London looks great."),
                new("r", "p", time.AddMinutes(5), 8, "He is elite.")])], slate);
        var processor = CreateProcessor(db, source);
        await processor.ProcessAsync(source.Key, false, default);
        var original = await db.DiscussionComments.OrderBy(c => c.Id).Select(c => new { c.Id, c.ParentSourceId, c.Body, c.LikeCount }).ToArrayAsync();
        Assert.Null(await processor.RescoreAsync(slate with { PostgameMinutes = 120 }, default));
        Assert.NotNull(await processor.RescoreAsync(slate, default));
        Assert.Equal(original, await db.DiscussionComments.OrderBy(c => c.Id).Select(c => new { c.Id, c.ParentSourceId, c.Body, c.LikeCount }).ToArrayAsync());
        Assert.Equal(2, await db.PlayerMentions.CountAsync());
        var highlights = await CreateQuery(db, minimumMentions: 5).GetHighlightsAsync(source.Key, default);
        Assert.Equal("Drake London", highlights?.MostDiscussed?.Name);
        Assert.Null(highlights?.Positive);
    }

    [Fact]
    public async Task SnapshotHighlights_SelectTopPositiveAndNegativeImpact()
    {
        await using var db = CreateDb();
        SeedPlayers(db);
        var processor = CreateProcessor(db, StandardSource());
        await processor.ProcessAsync("2026-week-4", skipIfProcessed: false, CancellationToken.None);
        var query = CreateQuery(db);

        var highlights = await query.GetHighlightsAsync("2026-week-4", CancellationToken.None);

        Assert.NotNull(highlights);
        Assert.Equal("Drake London", highlights.Positive?.Name);
        Assert.Equal("Justin Jefferson", highlights.Negative?.Name);
        Assert.True(highlights.Positive?.Impact > 0);
        Assert.True(highlights.Negative?.Impact < 0);
    }

    [Fact]
    public async Task SnapshotHighlights_InsufficientSamplePlayerDoesNotWin()
    {
        await using var db = CreateDb();
        SeedPlayers(db);
        var processor = CreateProcessor(db, StandardSource(includeViralOneOff: true));
        await processor.ProcessAsync("2026-week-4", skipIfProcessed: false, CancellationToken.None);
        var query = CreateQuery(db, minimumMentions: 2);

        var highlights = await query.GetHighlightsAsync("2026-week-4", CancellationToken.None);

        Assert.NotEqual("One Comment Wonder", highlights?.Positive?.Name);
    }

    [Fact]
    public async Task SnapshotHighlights_SelectMostInfluentialDirectionalComment()
    {
        await using var db = CreateDb();
        SeedPlayers(db);
        var processor = CreateProcessor(db, StandardSource());
        await processor.ProcessAsync("2026-week-4", skipIfProcessed: false, CancellationToken.None);
        var query = CreateQuery(db);

        var highlights = await query.GetHighlightsAsync("2026-week-4", CancellationToken.None);

        Assert.Contains("monster league winner", highlights?.Positive?.TopInfluence?.CommentExcerpt);
        Assert.Contains("washed, awful, and terrible", highlights?.Negative?.TopInfluence?.CommentExcerpt);
        Assert.True(highlights?.Positive?.TopInfluence?.SentimentContribution > 0);
        Assert.True(highlights?.Negative?.TopInfluence?.SentimentContribution < 0);
    }

    [Fact]
    public async Task ParentInheritedTarget_PreservesParentButScoresChildContext()
    {
        await using var db = CreateDb();
        SeedPlayers(db);
        var analyzer = new CapturingSentimentAnalyzer();
        var processor = CreateProcessor(db, ParentInheritanceSource(), analyzer);

        await processor.ProcessAsync("context-test", skipIfProcessed: false, CancellationToken.None);

        var request = Assert.Single(analyzer.Requests, item => item.FullText == "Dropping this dude immediately.");
        Assert.Contains("Parent: Pitts got 2 targets.", request.Context);
        Assert.Contains("Comment: Dropping this dude immediately.", request.Context);
        Assert.Contains("Target context: Dropping this dude immediately.", request.Context);
        Assert.Contains("Target: Kyle Pitts", request.Context);

        var mention = await db.PlayerMentions
            .Include(item => item.Player)
            .Include(item => item.Comment)
            .SingleAsync(item => item.Comment.Body == "Dropping this dude immediately.");
        Assert.Equal("Kyle Pitts", mention.Player.Name);
        Assert.Equal(TargetAttributionMethods.ParentInherited, mention.TargetAttributionMethod);
        Assert.Equal(0.90, mention.TargetConfidence);
        Assert.Equal(TargetPerspectives.Unknown, mention.TargetPerspective);
    }

    [Fact]
    public async Task LowSemanticConfidenceMention_PreservesActionsButDoesNotScoreAggregateSentiment()
    {
        await using var db = CreateDb();
        SeedPlayers(db);
        var analyzer = new CapturingSentimentAnalyzer(
            finalSentimentScore: -0.8,
            semanticConfidence: 0.20);
        var processor = CreateProcessor(
            db,
            new SnapshotSourceData(
                "low-confidence-test",
                "Low Confidence Test",
                2026,
                4,
                [
                    Post(
                        "post-low-confidence",
                        "OFFICIAL TEST THREAD",
                        "2026-09-20T17:00:00Z",
                        Comment("low-confidence-comment", null, 25, "Drop Pitts immediately."))
                ]),
            analyzer);

        await processor.ProcessAsync("low-confidence-test", skipIfProcessed: false, CancellationToken.None);

        var mention = await db.PlayerMentions.SingleAsync();
        var aggregate = await db.SnapshotPlayerAggregates.SingleAsync();

        Assert.Equal(0.20, mention.SemanticConfidence);
        Assert.Equal(AnalysisDispositions.MentionOnly, mention.AnalysisDisposition);
        Assert.Equal(AnalysisDispositionReasons.LowSemanticConfidence, mention.AnalysisDispositionReason);
        Assert.Equal(1, aggregate.MentionCount);
        Assert.Equal(0, aggregate.ScoredMentionCount);
        Assert.Equal(1, aggregate.MentionOnlyCount);
        Assert.False(aggregate.HasScoredSentiment);
        Assert.Equal(0, aggregate.CommunitySentimentScore);
        Assert.Equal(0, aggregate.NegativeCount);
        Assert.Equal(1, aggregate.DropCount);
    }

    [Fact]
    public async Task MapsSleeperByIdentityCachesBothListsAndDistinguishesMissingFromZero()
    {
        await using var db = CreateDb();
        using var temp = await SnapshotFixtureDirectory.CreateAsync("test", "{}");
        var environment = new FakeEnvironment(temp.Root);
        var handler = new SleeperHandler();
        var service = new SleeperService(handler, environment, TimeProvider.System, NullLogger<SleeperService>.Instance);
        var player = new Player { Name = "Jordan Love", Team = "GB", Position = "QB" };
        db.Players.Add(player);
        await db.SaveChangesAsync();
        await service.SyncPlayersAsync(db, default);
        await service.SyncPlayersAsync(db, default);
        Assert.Equal(2, await db.Players.CountAsync());
        Assert.Equal("123", player.SleeperId);
        var second = await db.Players.SingleAsync(p => p.SleeperId == "234");
        var result = await service.TrendsAsync(db, default);
        Assert.Equal(new TrendCount(9, 2), result.Players[player.Id].Adds);
        Assert.Equal(new TrendCount(0, 3), result.Players[second.Id].Adds);
        Assert.Null(result.Players[player.Id].Drops);
        Assert.Null(result.DropListSize);
        Assert.Equal(3, result.AddListSize);
        await service.TrendsAsync(db, default);
        Assert.Equal(3, handler.Requests);
    }

    private sealed class SleeperHandler : HttpMessageHandler, IHttpClientFactory
    {
        public int Requests;
        public HttpClient CreateClient(string name) => new(this, false) { BaseAddress = new Uri("https://example.test/v1/") };
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Requests);
            var path = request.RequestUri!.PathAndQuery;
            if (path == "/v1/players/nfl/trending/drop?lookback_hours=24&limit=100")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            object data = path switch
            {
                "/v1/players/nfl" => new Dictionary<string, object>
                {
                    ["123"] = new { full_name = "Jordan Love", active = true, team = "GB", position = "QB" },
                    ["234"] = new { full_name = "Jeremiyah Love", active = true, team = "ARI", position = "RB" }
                },
                "/v1/players/nfl/trending/add?lookback_hours=24&limit=100" =>
                    new[] { new { player_id = "123", count = 9 }, new { player_id = "456", count = 25 },
                        new { player_id = "234", count = 0 } },
                _ => throw new InvalidOperationException(path)
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(data) });
        }
    }

    [Fact]
    public async Task GameReactionsResolveWholeNamesAndFlagUncertainSurnamesBeforeScoring()
    {
        await using var db = CreateDb();
        await new DemoDataSeeder(db, new FakeEnvironment(AppContext.BaseDirectory), NullLogger<DemoDataSeeder>.Instance)
            .SeedAsync(default);
        var time = DateTimeOffset.Parse("2026-12-13T18:00:00Z");
        var slate = new NflSlate(new NflWeek(2026, 2, 14),
            [new(time, time.AddHours(6), "GB", "MIN"), new(time.AddHours(4), time.AddHours(10), "ARI", "LAR")],
            180, new Dictionary<string, string> { ["GB"] = "Packers", ["ARI"] = "Cardinals" });
        SnapshotSourceComment Comment(string id, string body, int hour = 1, string? parent = null) =>
            new(id, parent, time.AddHours(hour), 2, body);
        var source = new SnapshotSourceData(slate.Week.Key, "Game reactions", 2026, 14,
            [new SnapshotSourcePost("thread", "Bluesky conversation", time, [
                Comment("kraft1", "Just awful seeing Tucker Kraft go down, again."),
                Comment("kraft2", "The Packers say Tucker Kraft has a knee injury and is questionable to return."),
                Comment("douglas1", "lmao Jalen Tolbert just got touchdownmogged by Caleb Douglas"),
                Comment("douglas2", "Miami Dolphins rookie wide receiver Caleb Douglas exited Sunday's Week 14 game against the Bears with a quad injury and is questionable to return. #NFL #FantasyFootball"),
                Comment("white", "When you come out with Tai Felton and Cody White as your receivers, I'm pretty sure that's a run play."),
                Comment("early", "Love is awesome"),
                Comment("both", "Love is awesome", 5, "kraft1"),
                Comment("late", "Love is awesome", 8),
                Comment("named", "Jordan Love is awesome", 8),
                Comment("none", "Love is awesome", 11),
                Comment("weak-parent", "He is great.", 2, "early"),
                Comment("unknown", "Caleb Exampleton is washed.", 1, "kraft1"),
                Comment("team", "ARI Love is awesome", 5),
                Comment("nickname", "Love is awesome #Packers", 8),
                Comment("multiple", "Tucker Kraft and Tre Tucker are both good. Tucker Kraft looks great.")
            ])], slate);
        await CreateProcessor(db, source).ProcessAsync(source.Key, false, default);
        var mentions = await db.PlayerMentions.Include(m => m.Player).Include(m => m.Comment).ToListAsync();
        string[] Names(string id) => mentions.Where(m => m.Comment.SourceId == id).Select(m => m.Player.Name).Order().ToArray();
        Assert.Equal(["Tucker Kraft"], Names("kraft1"));
        Assert.Equal(["Tucker Kraft"], Names("kraft2"));
        Assert.Equal(["Caleb Douglas", "Jalen Tolbert"], Names("douglas1"));
        Assert.Equal(["Caleb Douglas"], Names("douglas2"));
        Assert.Equal(["Cody White", "Tai Felton"], Names("white"));
        Assert.Equal(["Tre Tucker", "Tucker Kraft"], Names("multiple"));
        Assert.Equal(["Jordan Love"], Names("early"));
        Assert.Equal(["Jeremiyah Love"], Names("late"));
        Assert.Equal(["Jordan Love"], Names("named"));
        Assert.Equal(["Jeremiyah Love"], Names("team"));
        Assert.Equal(["Jordan Love"], Names("nickname"));
        var timed = Assert.Single(mentions, m => m.Comment.SourceId == "early");
        Assert.Equal(TargetAttributionMethods.GameWindow, timed.TargetAttributionMethod);
        Assert.Equal(0.70, timed.TargetConfidence);
        foreach (var id in new[] { "both", "none", "weak-parent", "unknown" })
        {
            Assert.Empty(Names(id));
            Assert.NotNull((await db.DiscussionComments.SingleAsync(c => c.SourceId == id)).ResolutionIssue);
        }
    }

    [Fact]
    public async Task SnapshotFixture_ProducesExpectedTargetAttributionBreakdown()
    {
        await using var db = CreateDb();
        var environment = new FakeEnvironment(AppContext.BaseDirectory);
        var seeder = new DemoDataSeeder(db, environment, NullLogger<DemoDataSeeder>.Instance);
        await seeder.SeedAsync(CancellationToken.None);
        var source = await CreateJsonSource(AppContext.BaseDirectory)
            .LoadAsync("2026-week-4", CancellationToken.None);
        var processor = CreateProcessor(db, source);

        await processor.ProcessAsync("2026-week-4", skipIfProcessed: false, CancellationToken.None);

        Assert.Equal(203, await db.DiscussionComments.CountAsync());
        Assert.Equal(209, await db.PlayerMentions.CountAsync());
        Assert.Equal(206, await CountMentionsByMethodAsync(db, TargetAttributionMethods.Explicit));
        Assert.Equal(2, await CountMentionsByMethodAsync(db, TargetAttributionMethods.ParentInherited));
        Assert.Equal(1, await CountMentionsByMethodAsync(db, TargetAttributionMethods.AncestorInherited));
        Assert.Equal(0, await CountMentionsByMethodAsync(db, TargetAttributionMethods.ThreadTitleInherited));
    }

    [Fact]
    public async Task ProcessingSameSnapshotTwice_DoesNotDuplicateAnalytics()
    {
        await using var db = CreateDb();
        SeedPlayers(db);
        var processor = CreateProcessor(db, StandardSource());

        await processor.ProcessAsync("2026-week-4", skipIfProcessed: false, CancellationToken.None);
        var firstMentionCount = await db.PlayerMentions.CountAsync();
        var firstAggregateCount = await db.SnapshotPlayerAggregates.CountAsync();
        await processor.ProcessAsync("2026-week-4", skipIfProcessed: false, CancellationToken.None);

        Assert.Equal(firstMentionCount, await db.PlayerMentions.CountAsync());
        Assert.Equal(firstAggregateCount, await db.SnapshotPlayerAggregates.CountAsync());
    }

    private static FantasySentimentDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<FantasySentimentDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        return new FantasySentimentDbContext(options);
    }

    private static void SeedPlayers(FantasySentimentDbContext db)
    {
        db.Players.AddRange(
            Player("Christian McCaffrey", "SF", "RB", "CMC"),
            Player("Justin Jefferson", "MIN", "WR", "Jefferson", "JJettas"),
            Player("Drake London", "ATL", "WR", "London", "Drake London"),
            Player("Tank Bigsby", "JAX", "RB", "Tank", "Tank Bigsby"),
            Player("Kyle Pitts", "ATL", "TE", "Pitts"),
            Player("One Comment Wonder", "FA", "WR", "One Comment Wonder"));
        db.SaveChanges();
    }

    private static Player Player(string name, string team, string position, params string[] aliases)
    {
        return new Player
        {
            Name = name,
            Team = team,
            Position = position,
            IsActive = true,
            Aliases = aliases.Select(alias => new PlayerAlias { Alias = alias }).ToList()
        };
    }

    private static SnapshotProcessingService CreateProcessor(
        FantasySentimentDbContext db,
        SnapshotSourceData source,
        ISentimentAnalyzer? sentimentAnalyzer = null)
    {
        return new SnapshotProcessingService(
            db,
            new StaticSnapshotSource(source),
            new CommentTargetResolver(
                new PlayerMentionDetector(),
                NullLogger<CommentTargetResolver>.Instance),
            sentimentAnalyzer
                ?? new RuleBasedFantasySentimentAnalyzer(new FantasySentimentAnalyzer(new TestOptionsMonitor<SentimentLexiconOptions>(Lexicon()))),
            new TargetContextBuilder(new MentionContextExtractor()),
            new ThreadContextBuilder(),
            new FantasyIntentClassifier(new TestOptionsMonitor<IntentLexiconOptions>(Intents())),
            new LikeWeightCalculator(),
            new SentimentScoringPolicy(),
            NullLogger<SnapshotProcessingService>.Instance);
    }

    private static SnapshotQueryService CreateQuery(
        FantasySentimentDbContext db,
        int minimumMentions = 1,
        string defaultSnapshotKey = "2026-week-4")
    {
        return new SnapshotQueryService(
            db,
            Options.Create(new DashboardHighlightOptions
            {
                MinimumMentions = minimumMentions,
                MinimumSampleStrength = 0,
                ExcludeLowConfidence = false,
                MinimumAbsoluteSentimentChange = 0.01,
                CommentExcerptLength = 190
            }),
            snapshotProcessingOptions: Options.Create(new SnapshotProcessingOptions
            {
                DefaultSnapshotKey = defaultSnapshotKey
            }));
    }

    private static JsonSnapshotSource CreateJsonSource(string root)
    {
        return new JsonSnapshotSource(
            new FakeEnvironment(root),
            Options.Create(new SnapshotProcessingOptions
            {
                FixtureDirectory = "SeedData/Snapshots"
            }),
            NullLogger<JsonSnapshotSource>.Instance);
    }

    private static async Task<SnapshotPlayerAggregate> AggregateForAsync(
        FantasySentimentDbContext db,
        string playerName)
    {
        return await db.SnapshotPlayerAggregates
            .Include(aggregate => aggregate.Player)
            .SingleAsync(aggregate => aggregate.Player.Name == playerName);
    }

    private static Task<int> CountMentionsByMethodAsync(
        FantasySentimentDbContext db,
        string method)
    {
        return db.PlayerMentions.CountAsync(mention => mention.TargetAttributionMethod == method);
    }

    private static SnapshotSourceData StandardSource(bool includeViralOneOff = false)
    {
        var mondayComments = new List<SnapshotSourceComment>
        {
            Comment("mon-1", null, 50, "Drake London is a stud after this breakout."),
            Comment("mon-2", null, 150, "JJettas is a panic sell and looks useless."),
            Comment("mon-3", null, 5, "CMC is still great.")
        };

        if (includeViralOneOff)
        {
            mondayComments.Add(Comment(
                "mon-viral",
                null,
                10_000,
                "One Comment Wonder is elite, incredible, and the best player alive."));
        }

        var posts = new List<SnapshotSourcePost>
        {
            Post(
                "post-thu",
                "OFFICIAL THURSDAY NIGHT GAME THREAD",
                "2026-09-17T23:00:00Z",
                Comment("thu-1", null, 500, "Drake London is an elite monster league winner and smash start."),
                Comment("thu-2", null, 100, "Jefferson is cooked and unstartable in this offense."),
                Comment("thu-3", null, 20, "Tank Bigsby is a must add waiver steal.")),
            Post(
                "post-sun",
                "OFFICIAL SUNDAY GAME THREAD",
                "2026-09-20T17:00:00Z",
                Comment("sun-1", null, 250, "London looks great and locked in."),
                Comment("sun-2", null, 500, "Jefferson looks washed, awful, and terrible."),
                Comment("sun-3", "sun-2", 10, "CMC is automatic and elite.")),
            Post(
                "post-mon",
                "OFFICIAL MONDAY NIGHT GAME THREAD",
                "2026-09-22T00:15:00Z",
                mondayComments.ToArray())
        };

        return new SnapshotSourceData("2026-week-4", "2026 Week 4", 2026, 4, posts);
    }

    private static SnapshotSourceData ParentInheritanceSource()
    {
        return new SnapshotSourceData(
            "context-test",
            "Context Test",
            2026,
            4,
            [
                Post(
                    "post-context",
                    "OFFICIAL CONTEXT TEST THREAD",
                    "2026-09-20T17:00:00Z",
                    Comment("ctx-parent", null, 12, "Pitts got 2 targets."),
                    Comment("ctx-child", "ctx-parent", 8, "Dropping this dude immediately."))
            ]);
    }

    private static SnapshotSourcePost Post(
        string sourceId,
        string title,
        string createdAt,
        params SnapshotSourceComment[] comments)
    {
        return new SnapshotSourcePost(
            sourceId,
            title,
            DateTimeOffset.Parse(createdAt),
            comments);
    }

    private static SnapshotSourceComment Comment(
        string sourceId,
        string? parentSourceId,
        int score,
        string body)
    {
        return new SnapshotSourceComment(
            sourceId,
            parentSourceId,
            DateTimeOffset.UtcNow,
            score,
            body);
    }

    private static SentimentLexiconOptions Lexicon()
    {
        return new SentimentLexiconOptions
        {
            PositiveTerms = [ "elite", "monster", "league winner", "smash start", "great", "locked in", "must add", "waiver steal", "automatic", "stud", "breakout", "incredible" ],
            NegativeTerms = [ "cooked", "unstartable", "washed", "awful", "terrible", "panic", "sell", "useless" ],
            Intensifiers = [ "absolutely" ],
            Negators = [ "not", "never" ]
        };
    }

    private static IntentLexiconOptions Intents()
    {
        return new IntentLexiconOptions
        {
            Add = [ "add", "must add", "waiver" ],
            Drop = [ "drop" ],
            Start = [ "start", "smash start" ],
            Sit = [ "sit", "bench", "unstartable" ],
            Buy = [ "buy" ],
            Sell = [ "sell" ],
            Hold = [ "hold" ],
            Injury = [ "hurt", "injury" ],
            Hype = [ "league winner", "breakout", "monster" ],
            Panic = [ "panic" ]
        };
    }

    private sealed class StaticSnapshotSource(SnapshotSourceData source) : ISnapshotSource
    {
        public Task<SnapshotSourceData> LoadAsync(string key, CancellationToken cancellationToken)
        {
            return Task.FromResult(source);
        }
    }

    private sealed class CapturingSentimentAnalyzer(
        double finalSentimentScore = -0.5,
        double semanticConfidence = 1) : ISentimentAnalyzer
    {
        public List<TargetedSentimentRequest> Requests { get; } = [];

        public ValueTask<TargetedSentimentResult> AnalyzeAsync(
            TargetedSentimentRequest request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return ValueTask.FromResult(new TargetedSentimentResult(
                finalSentimentScore,
                finalSentimentScore,
                TargetedSentimentResult.CategoryFromScore(finalSentimentScore),
                finalSentimentScore,
                null,
                0,
                nameof(CapturingSentimentAnalyzer),
                request.Context,
                $"semanticConfidence={semanticConfidence:0.###}",
                semanticConfidence));
        }
    }

    private sealed class FakeEnvironment(string root) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = root;
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class SnapshotFixtureDirectory : IDisposable
    {
        private SnapshotFixtureDirectory(string root)
        {
            Root = root;
        }

        public string Root { get; }

        public static async Task<SnapshotFixtureDirectory> CreateAsync(string key, string json)
        {
            var root = Path.Combine(Path.GetTempPath(), $"fantasy-snapshot-tests-{Guid.NewGuid():N}");
            var directory = Path.Combine(root, "SeedData", "Snapshots");
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(Path.Combine(directory, $"{key}.json"), json);
            return new SnapshotFixtureDirectory(root);
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }
}
