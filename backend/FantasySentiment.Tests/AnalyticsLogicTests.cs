using FantasySentiment.Api.Data;
using FantasySentiment.Api.Domain;
using FantasySentiment.Api.Options;
using FantasySentiment.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VaderSharp2;

namespace FantasySentiment.Tests;

public sealed class AnalyticsLogicTests
{
    [Fact]
    public void MentionDetector_MatchesAliasesAndSkipsAmbiguousSingleNames()
    {
        var detector = new PlayerMentionDetector();
        var players = new[]
        {
            new Player
            {
                Id = 1,
                Name = "Christian McCaffrey",
                Team = "SF",
                Position = "RB",
                Aliases = [new PlayerAlias { Alias = "CMC" }]
            },
            new Player
            {
                Id = 2,
                Name = "Javonte Williams",
                Team = "DAL",
                Position = "RB",
                Aliases = [new PlayerAlias { Alias = "Williams" }]
            }
        };

        var cmcMatches = detector.DetectMentions("CMC looks absolutely insane today.", players);
        var ambiguousMatches = detector.DetectMentions("Williams is a start this week.", players);

        Assert.Single(cmcMatches);
        Assert.Equal("Christian McCaffrey", cmcMatches[0].PlayerName);
        Assert.Empty(ambiguousMatches);
    }

    [Fact]
    public void SentimentAnalyzer_HandlesPositiveNegativeAndNegators()
    {
        var analyzer = new FantasySentimentAnalyzer(new TestOptionsMonitor<SentimentLexiconOptions>(Lexicon()));

        var positive = analyzer.Analyze("Puka is absolutely elite. League winner.");
        var negative = analyzer.Analyze("Pitts is washed and unstartable.");
        var negated = analyzer.Analyze("Breece is not useless.");

        Assert.Equal(SentimentCategories.Positive, positive.Category);
        Assert.Equal(SentimentCategories.Negative, negative.Category);
        Assert.Equal(SentimentCategories.Positive, negated.Category);
    }

    [Fact]
    public async Task VaderSentiment_HandlesPositiveNegativeNegationAndIntensifiers()
    {
        var analyzer = VaderAnalyzer();
        var mention = TestMention();

        var positive = await analyzer.AnalyzeAsync(
            new TargetedSentimentRequest("CMC is very good.", "CMC is very good.", mention),
            CancellationToken.None);
        var negative = await analyzer.AnalyzeAsync(
            new TargetedSentimentRequest("CMC is very bad.", "CMC is very bad.", mention),
            CancellationToken.None);
        var negated = await analyzer.AnalyzeAsync(
            new TargetedSentimentRequest("CMC is not bad at all.", "CMC is not bad at all.", mention),
            CancellationToken.None);
        var basePositive = await analyzer.AnalyzeAsync(
            new TargetedSentimentRequest("CMC is good.", "CMC is good.", mention),
            CancellationToken.None);

        Assert.Equal(SentimentCategories.Positive, positive.SentimentCategory);
        Assert.Equal(SentimentCategories.Negative, negative.SentimentCategory);
        Assert.Equal(SentimentCategories.Positive, negated.SentimentCategory);
        Assert.True(positive.RawSentimentScore > basePositive.RawSentimentScore);
    }

    [Fact]
    public void VaderSharp2_EmojiAudit_ReturnsCompoundScores()
    {
        var analyzer = new SentimentIntensityAnalyzer();
        var samples = new[]
        {
            "Bijan",
            "Bijan 📈",
            "Bijan 📉",
            "Bijan 🔥",
            "Bijan 🚀",
            "Bijan 💀",
            "Bijan 😢",
            "Bijan 🐐"
        };

        var scores = samples
            .Select(sample => (Text: sample, Score: analyzer.PolarityScores(sample).Compound))
            .ToList();

        foreach (var score in scores)
        {
            Console.WriteLine($"{score.Text}: {score.Score:0.###}");
            Assert.InRange(score.Score, -1, 1);
        }

        Assert.Equal(samples.Length, scores.Count);
    }

    [Theory]
    [InlineData("CMC is absolutely disgusting.", "Christian McCaffrey", SentimentCategories.Positive)]
    [InlineData("Jefferson is washed.", "Justin Jefferson", SentimentCategories.Negative)]
    [InlineData("CMC is a league winner.", "Christian McCaffrey", SentimentCategories.Positive)]
    public async Task VaderSentiment_AppliesFantasyLanguageAdjustments(
        string text,
        string playerName,
        string expectedCategory)
    {
        var players = TestPlayers();
        var detector = new PlayerMentionDetector();
        var contextExtractor = new MentionContextExtractor();
        var analyzer = VaderAnalyzer();
        var match = detector.DetectMentions(text, players).Single(match => match.PlayerName == playerName);

        var result = await AnalyzeAsync(text, match, contextExtractor, analyzer);

        Assert.Equal(expectedCategory, result.SentimentCategory);
        Assert.NotNull(result.ModelScore);
        Assert.Contains("vader=", result.Diagnostics);
    }

    [Fact]
    public void IntentClassifier_ClassifiesDropForBothSides()
    {
        var classifier = new FantasyIntentClassifier(new TestOptionsMonitor<IntentLexiconOptions>(Intents()));
        var andrew = new PlayerMentionMatch(1, "Mark Andrews", "BAL", "TE", "Andrews", 14, 7);
        var likely = new PlayerMentionMatch(2, "Isaiah Likely", "BAL", "TE", "Likely", 26, 6);

        var text = "Should I drop Andrews for Likely?";

        Assert.Equal(FantasyIntents.Drop, classifier.Classify(text, andrew));
        Assert.Equal(FantasyIntents.Add, classifier.Classify(text, likely));
    }

    [Fact]
    public async Task TargetedSentiment_UsesMentionContextForMultiplePlayers()
    {
        var players = TestPlayers();
        var detector = new PlayerMentionDetector();
        var contextExtractor = new MentionContextExtractor();
        var analyzer = new RuleBasedFantasySentimentAnalyzer(
            new FantasySentimentAnalyzer(new TestOptionsMonitor<SentimentLexiconOptions>(Lexicon())));
        var text = "CMC looked great but Purdy was awful.";
        var matches = detector.DetectMentions(text, players);

        var cmc = await AnalyzeAsync(text, matches.Single(match => match.PlayerName == "Christian McCaffrey"), contextExtractor, analyzer);
        var purdy = await AnalyzeAsync(text, matches.Single(match => match.PlayerName == "Brock Purdy"), contextExtractor, analyzer);

        Assert.Equal(SentimentCategories.Positive, cmc.SentimentCategory);
        Assert.Equal(SentimentCategories.Negative, purdy.SentimentCategory);
    }

    [Fact]
    public async Task VaderTargetedSentiment_UsesMentionContextForMultiplePlayers()
    {
        var players = TestPlayers();
        var detector = new PlayerMentionDetector();
        var contextExtractor = new MentionContextExtractor();
        var analyzer = VaderAnalyzer();
        var text = "CMC looked great but Purdy was awful.";
        var matches = detector.DetectMentions(text, players);

        var cmc = await AnalyzeAsync(text, matches.Single(match => match.PlayerName == "Christian McCaffrey"), contextExtractor, analyzer);
        var purdy = await AnalyzeAsync(text, matches.Single(match => match.PlayerName == "Brock Purdy"), contextExtractor, analyzer);

        Assert.Equal(SentimentCategories.Positive, cmc.SentimentCategory);
        Assert.Equal(SentimentCategories.Negative, purdy.SentimentCategory);
    }

    [Fact]
    public void ThreadContextBuilder_IncludesThreadParentCommentAndTarget()
    {
        var builder = new ThreadContextBuilder();
        var context = builder.Build(
            "Baker Mayfield unlocks the rookie WR room",
            "Baker looked shaky early, so I'm not buying every pass catcher.",
            "Egbuka is a league winner if Baker keeps pushing volume.",
            "Egbuka is a league winner",
            "Emeka Egbuka");

        Assert.Contains("Thread title: Baker Mayfield", context);
        Assert.Contains("Parent: Baker looked shaky", context);
        Assert.Contains("Comment: Egbuka is a league winner", context);
        Assert.Contains("Target context: Egbuka is a league winner", context);
        Assert.Contains("Target: Emeka Egbuka", context);
    }

    [Fact]
    public async Task ThreadContextBuilder_AllowsTargetSpecificFantasyCorrection()
    {
        var builder = new ThreadContextBuilder();
        var analyzer = VaderAnalyzer();
        var mention = new PlayerMentionMatch(6, "Emeka Egbuka", "TB", "WR", "Egbuka", 0, 6);
        var context = builder.Build(
            "Baker Mayfield unlocks the rookie WR room",
            "Baker looked shaky early, so I'm not buying every pass catcher.",
            "Egbuka is a league winner if Baker keeps pushing volume.",
            "Egbuka is a league winner",
            "Emeka Egbuka");

        var result = await analyzer.AnalyzeAsync(
            new TargetedSentimentRequest("Egbuka is a league winner if Baker keeps pushing volume.", context, mention),
            CancellationToken.None);

        Assert.Equal(SentimentCategories.Positive, result.SentimentCategory);
    }

    [Theory]
    [InlineData("CMC is absolutely disgusting.", "Christian McCaffrey", SentimentCategories.Positive)]
    [InlineData("Jefferson is washed.", "Justin Jefferson", SentimentCategories.Negative)]
    [InlineData("Thanks for the 2 points Adams.", "Davante Adams", SentimentCategories.Negative)]
    [InlineData("Adams I hope both sides of your pillow are cool as fuck tonight.", "Davante Adams", SentimentCategories.Positive)]
    public async Task TargetedSentiment_HandlesFantasyLanguage(
        string text,
        string playerName,
        string expectedCategory)
    {
        var players = TestPlayers();
        var detector = new PlayerMentionDetector();
        var contextExtractor = new MentionContextExtractor();
        var analyzer = new RuleBasedFantasySentimentAnalyzer(
            new FantasySentimentAnalyzer(new TestOptionsMonitor<SentimentLexiconOptions>(Lexicon())));
        var match = detector.DetectMentions(text, players).Single(match => match.PlayerName == playerName);

        var result = await AnalyzeAsync(text, match, contextExtractor, analyzer);

        Assert.Equal(expectedCategory, result.SentimentCategory);
    }

    [Fact]
    public async Task SentimentAndIntent_RemainSeparateSignals()
    {
        var players = TestPlayers();
        var detector = new PlayerMentionDetector();
        var contextExtractor = new MentionContextExtractor();
        var sentimentAnalyzer = new RuleBasedFantasySentimentAnalyzer(
            new FantasySentimentAnalyzer(new TestOptionsMonitor<SentimentLexiconOptions>(Lexicon())));
        var intentClassifier = new FantasyIntentClassifier(new TestOptionsMonitor<IntentLexiconOptions>(Intents()));
        var sellText = "I love Breece but I'm selling high.";
        var sellMatch = detector.DetectMentions(sellText, players).Single();

        var sellSentiment = await AnalyzeAsync(sellText, sellMatch, contextExtractor, sentimentAnalyzer);

        Assert.Equal(SentimentCategories.Positive, sellSentiment.SentimentCategory);
        Assert.Equal(FantasyIntents.Sell, intentClassifier.Classify(sellText, sellMatch));

        var injuryText = "Is Jefferson hurt?";
        var injuryMatch = detector.DetectMentions(injuryText, players).Single();
        var injurySentiment = await AnalyzeAsync(injuryText, injuryMatch, contextExtractor, sentimentAnalyzer);

        Assert.Equal(SentimentCategories.Neutral, injurySentiment.SentimentCategory);
        Assert.Equal(FantasyIntents.Injury, intentClassifier.Classify(injuryText, injuryMatch));
    }

    [Fact]
    public void LikeWeight_UsesBoundedDiminishingReturns()
    {
        var calculator = new LikeWeightCalculator();

        var zero = calculator.Calculate(0);
        var one = calculator.Calculate(1);
        var two = calculator.Calculate(2);
        var ten = calculator.Calculate(10);
        var hundred = calculator.Calculate(100);
        var thousand = calculator.Calculate(1000);
        var negative = calculator.Calculate(-20);
        var extreme = calculator.Calculate(1_000_000);

        Assert.Equal(1, zero);
        Assert.Equal(1, one);
        Assert.True(two > one);
        Assert.True(ten > two);
        Assert.True(hundred > ten);
        Assert.True(thousand > hundred);
        Assert.True(thousand < hundred * 1.5);
        Assert.Equal(zero, negative);
        Assert.Equal(6, extreme);
    }

    [Fact]
    public void BuzzScore_UsesRecentRateAgainstBaseline()
    {
        var calculator = new BuzzScoreCalculator();
        var buzz = calculator.Calculate(15, TimeSpan.FromHours(1), 24, TimeSpan.FromHours(24));

        Assert.True(buzz > 10);
    }

    [Fact]
    public async Task SnapshotAggregation_CreatesPlayerSnapshotFromMentions()
    {
        var options = new DbContextOptionsBuilder<FantasySentimentDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;

        await using var db = new FantasySentimentDbContext(options);
        var now = DateTimeOffset.UtcNow;
        var player = new Player { Name = "Puka Nacua", Team = "LAR", Position = "WR" };
        var post = new DiscussionThread
        {
            SourceId = "p1",
            FeedName = "fantasyfootball",
            Title = "thread",
            CreatedAt = now,
            CommentCount = 2
        };
        var comment = new DiscussionComment
        {
            SourceId = "c1",
            Post = post,
            Body = "Puka is elite",
            CreatedAt = now.AddMinutes(-10),
            LikeCount = 8
        };

        db.Add(player);
        db.Add(post);
        db.Add(comment);
        await db.SaveChangesAsync();

        db.PlayerMentions.Add(new PlayerMention
        {
            PlayerId = player.Id,
            CommentId = comment.Id,
            CreatedAt = comment.CreatedAt,
            RawSentimentScore = 0.7,
            FinalSentimentScore = 0.7,
            SentimentScore = 0.7,
            RuleBasedSentimentScore = 0.7,
            SentimentCategory = SentimentCategories.Positive,
            SentimentAnalyzer = nameof(RuleBasedFantasySentimentAnalyzer),
            SentimentContext = "Puka is elite",
            MatchedAlias = "Puka",
            Intent = FantasyIntents.Add,
            FantasyActions = FantasyActions.Add,
            LikeCount = 8,
            LikeWeight = 1.879,
            WeightedSentimentContribution = 1.315
        });
        await db.SaveChangesAsync();

        var service = new SnapshotAggregationService(
            db,
            new BuzzScoreCalculator(),
            new SentimentScoringPolicy(),
            Options.Create(new SnapshotOptions { IntervalMinutes = 5, RecentWindowMinutes = 60, BaselineWindowHours = 24 }),
            NullLogger<SnapshotAggregationService>.Instance);

        await service.GenerateSnapshotsAsync(now, CancellationToken.None);

        var snapshot = await db.PlayerSnapshots.SingleAsync();
        Assert.Equal(1, snapshot.MentionCount);
        Assert.Equal(1, snapshot.PositiveCount);
        Assert.Equal(1, snapshot.AddCount);
        Assert.Equal(0, snapshot.HypeCount);
        Assert.Equal(0, snapshot.PanicCount);
        Assert.Equal(0.7, snapshot.SentimentScore);
        Assert.Equal(0.7, snapshot.CommunitySentimentScore);
    }

    [Fact]
    public async Task SnapshotAggregation_UsesLikeWeightsForCommunitySentiment()
    {
        var options = new DbContextOptionsBuilder<FantasySentimentDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;

        await using var db = new FantasySentimentDbContext(options);
        var now = DateTimeOffset.UtcNow;
        var player = new Player { Name = "Davante Adams", Team = "LAR", Position = "WR" };
        var post = new DiscussionThread
        {
            SourceId = "p1",
            FeedName = "fantasyfootball",
            Title = "thread",
            CreatedAt = now,
            CommentCount = 2
        };
        var positiveComment = new DiscussionComment
        {
            SourceId = "c1",
            Post = post,
            Body = "Adams is great",
            CreatedAt = now.AddMinutes(-10),
            LikeCount = 1
        };
        var negativeComment = new DiscussionComment
        {
            SourceId = "c2",
            Post = post,
            Body = "Adams was awful",
            CreatedAt = now.AddMinutes(-8),
            LikeCount = 1000
        };

        db.Add(player);
        db.Add(post);
        db.AddRange(positiveComment, negativeComment);
        await db.SaveChangesAsync();

        var likeWeightCalculator = new LikeWeightCalculator();
        AddMention(db, player.Id, positiveComment, 0.8, likeWeightCalculator.Calculate(positiveComment.LikeCount));
        AddMention(db, player.Id, negativeComment, -0.8, likeWeightCalculator.Calculate(negativeComment.LikeCount));
        await db.SaveChangesAsync();

        var service = new SnapshotAggregationService(
            db,
            new BuzzScoreCalculator(),
            new SentimentScoringPolicy(),
            Options.Create(new SnapshotOptions { IntervalMinutes = 5, RecentWindowMinutes = 60, BaselineWindowHours = 24 }),
            NullLogger<SnapshotAggregationService>.Instance);

        await service.GenerateSnapshotsAsync(now, CancellationToken.None);

        var snapshot = await db.PlayerSnapshots.SingleAsync();
        Assert.Equal(0, snapshot.SentimentScore);
        Assert.InRange(snapshot.CommunitySentimentScore, -0.8, 0);
        Assert.True(snapshot.TotalLikeWeight < 6);
        Assert.Equal("Low", snapshot.Confidence);
    }

    private static SentimentLexiconOptions Lexicon()
    {
        return new SentimentLexiconOptions
        {
            PositiveTerms = [ "elite", "beast", "great", "love" ],
            NegativeTerms = [ "useless", "awful" ],
            PositivePhrases = [ "league winner", "cool as fuck", "pillow are cool" ],
            NegativePhrases = [ "thanks for the 2 points" ],
            PositiveSlang = [ "disgusting", "filthy", "cooking" ],
            NegativeSlang = [ "washed", "unstartable", "cooked" ],
            Intensifiers = [ "absolutely", "completely" ],
            Negators = [ "not", "never" ]
        };
    }

    private static IntentLexiconOptions Intents()
    {
        return new IntentLexiconOptions
        {
            Add = [ "add", "waiver" ],
            Drop = [ "drop" ],
            Start = [ "start" ],
            Sit = [ "sit", "bench" ],
            Buy = [ "buy" ],
            Sell = [ "sell", "selling", "sell high" ],
            Hold = [ "hold" ],
            Injury = [ "hurt" ],
            Hype = [ "league winner" ],
            Panic = [ "panic" ]
        };
    }

    private static IReadOnlyList<Player> TestPlayers()
    {
        return
        [
            new Player
            {
                Id = 1,
                Name = "Christian McCaffrey",
                Team = "SF",
                Position = "RB",
                Aliases = [new PlayerAlias { Alias = "CMC" }]
            },
            new Player
            {
                Id = 2,
                Name = "Brock Purdy",
                Team = "SF",
                Position = "QB",
                Aliases = [new PlayerAlias { Alias = "Purdy" }]
            },
            new Player
            {
                Id = 3,
                Name = "Justin Jefferson",
                Team = "MIN",
                Position = "WR",
                Aliases = [new PlayerAlias { Alias = "Jefferson" }]
            },
            new Player
            {
                Id = 4,
                Name = "Davante Adams",
                Team = "LAR",
                Position = "WR",
                Aliases = [new PlayerAlias { Alias = "Adams" }]
            },
            new Player
            {
                Id = 5,
                Name = "Breece Hall",
                Team = "NYJ",
                Position = "RB",
                Aliases = [new PlayerAlias { Alias = "Breece" }]
            },
            new Player
            {
                Id = 6,
                Name = "Emeka Egbuka",
                Team = "TB",
                Position = "WR",
                Aliases = [new PlayerAlias { Alias = "Egbuka" }]
            },
            new Player
            {
                Id = 7,
                Name = "Baker Mayfield",
                Team = "TB",
                Position = "QB",
                Aliases = [new PlayerAlias { Alias = "Baker" }]
            }
        ];
    }

    private static VaderSentimentAnalyzer VaderAnalyzer()
    {
        return new VaderSentimentAnalyzer(new FantasySentimentAnalyzer(new TestOptionsMonitor<SentimentLexiconOptions>(Lexicon())));
    }

    private static PlayerMentionMatch TestMention()
    {
        return new PlayerMentionMatch(1, "Christian McCaffrey", "SF", "RB", "CMC", 0, 3);
    }

    private static ValueTask<TargetedSentimentResult> AnalyzeAsync(
        string text,
        PlayerMentionMatch match,
        MentionContextExtractor contextExtractor,
        ISentimentAnalyzer analyzer)
    {
        var context = contextExtractor.ExtractContext(text, match);
        return analyzer.AnalyzeAsync(new TargetedSentimentRequest(text, context, match), CancellationToken.None);
    }

    private static void AddMention(
        FantasySentimentDbContext db,
        int playerId,
        DiscussionComment comment,
        double sentiment,
        double likeWeight)
    {
        db.PlayerMentions.Add(new PlayerMention
        {
            PlayerId = playerId,
            CommentId = comment.Id,
            CreatedAt = comment.CreatedAt,
            RawSentimentScore = sentiment,
            FinalSentimentScore = sentiment,
            SentimentScore = sentiment,
            RuleBasedSentimentScore = sentiment,
            SentimentCategory = TargetedSentimentResult.CategoryFromScore(sentiment),
            SentimentAnalyzer = nameof(RuleBasedFantasySentimentAnalyzer),
            SentimentContext = comment.Body,
            MatchedAlias = "Adams",
            Intent = FantasyIntents.General,
            LikeCount = comment.LikeCount,
            LikeWeight = likeWeight,
            WeightedSentimentContribution = Math.Round(sentiment * likeWeight, 3)
        });
    }

}

internal sealed class TestOptionsMonitor<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue => value;

    public T Get(string? name)
    {
        return value;
    }

    public IDisposable? OnChange(Action<T, string?> listener)
    {
        return null;
    }
}
