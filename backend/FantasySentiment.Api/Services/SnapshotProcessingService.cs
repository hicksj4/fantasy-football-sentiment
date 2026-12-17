using System.Diagnostics;
using FantasySentiment.Api.Data;
using FantasySentiment.Api.Domain;
using FantasySentiment.Api.Providers;
using Microsoft.EntityFrameworkCore;

namespace FantasySentiment.Api.Services;

public sealed class SnapshotProcessingService(
    FantasySentimentDbContext db,
    ISnapshotSource snapshotSource,
    ICommentTargetResolver targetResolver,
    ISentimentAnalyzer sentimentAnalyzer,
    TargetContextBuilder targetContextBuilder,
    ThreadContextBuilder threadContextBuilder,
    FantasyIntentClassifier intentClassifier,
    LikeWeightCalculator likeWeightCalculator,
    SentimentScoringPolicy sentimentScoringPolicy,
    ILogger<SnapshotProcessingService> logger,
    Microsoft.Extensions.Options.IOptions<Options.BlueskyOptions>? blueskyOptions = null)
{
    public async Task<AnalysisSnapshot> ProcessAsync(
        string key,
        bool skipIfProcessed,
        CancellationToken cancellationToken)
    {
        key = await snapshotSource.ResolveKeyAsync(key, cancellationToken);
        var existing = await db.AnalysisSnapshots
            .AsNoTracking()
            .FirstOrDefaultAsync(snapshot => snapshot.Key == key, cancellationToken);

        if (skipIfProcessed && existing?.Status == AnalysisSnapshotStatuses.Processed
            && (!key.StartsWith(NflWeek.Prefix, StringComparison.Ordinal)
                || existing.PostgameMinutes == (blueskyOptions?.Value.PostgameMinutes ?? 180)))
        {
            var completeness = await CheckSnapshotCompletenessAsync(existing, cancellationToken);
            if (completeness.IsComplete)
            {
                logger.LogInformation(
                    "Snapshot {SnapshotKey} is already processed and data is complete. Processing skipped.",
                    key);
                return existing;
            }

            logger.LogWarning(
                "Snapshot {SnapshotKey} is marked processed, but stored data is incomplete ({Reason}). Reprocessing snapshot.",
                key,
                completeness.Reason);
        }

        var stopwatch = Stopwatch.StartNew();
        var source = await snapshotSource.LoadAsync(key, cancellationToken);

        logger.LogInformation(
            "Loading snapshot {SnapshotKey}. Posts loaded: {PostCount}. Comments loaded: {CommentCount}.",
            source.Key,
            source.Posts.Count,
            source.Posts.Sum(post => post.Comments.Count));

        // Preserve the last successful sample if a refresh fails during scoring.
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        var snapshot = await UpsertSnapshotShellAsync(source, cancellationToken);
        await ReplaceSnapshotSourceDataAsync(snapshot.Id, cancellationToken);

        snapshot.Status = AnalysisSnapshotStatuses.Processing;
        snapshot.PostgameMinutes = source.Slate?.PostgameMinutes;
        snapshot.ProcessedAt = null;
        snapshot.TotalPosts = source.Posts.Count;
        snapshot.TotalComments = source.Posts.Sum(post => post.Comments.Count);
        snapshot.TotalPlayerMentions = 0;
        snapshot.UniquePlayersMentioned = 0;
        snapshot.ProcessingDurationMs = 0;
        snapshot.CommentsPerSecond = 0;
        await db.SaveChangesAsync(cancellationToken);

        await ImportSourceDataAsync(snapshot, source, cancellationToken);

        await ScoreAsync(snapshot, source.Slate, stopwatch, cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return snapshot;
    }

    // Re-run the language rules on exactly the same evidence. No feed requests,
    // refreshed likes, or changes to source rows and parent IDs.
    public async Task<AnalysisSnapshot?> RescoreAsync(NflSlate slate, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        var snapshot = await db.AnalysisSnapshots.SingleOrDefaultAsync(s => s.Key == slate.Week.Key, cancellationToken);
        if (snapshot is null || snapshot.Status != AnalysisSnapshotStatuses.Processed
            || snapshot.PostgameMinutes != slate.PostgameMinutes) return null;
        var times = await db.DiscussionComments.Where(c => c.Post.SnapshotId == snapshot.Id)
            .Select(c => c.CreatedAt).ToListAsync(cancellationToken);
        if (times.Count == 0 || times.Count != snapshot.TotalComments || !times.All(slate.Contains)) return null;

        await RemoveAnalysisAsync(snapshot.Id, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await ScoreAsync(snapshot, slate, stopwatch, cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return snapshot;
    }

    private async Task ScoreAsync(AnalysisSnapshot snapshot, NflSlate? slate, Stopwatch stopwatch,
        CancellationToken cancellationToken)
    {
        logger.LogInformation("Analyzing comments for snapshot {SnapshotKey}.", snapshot.Key);
        var mentionCount = await AnalyzeSnapshotCommentsAsync(snapshot.Id, slate, cancellationToken);
        var aggregateCount = await AggregateSnapshotAsync(snapshot.Id, cancellationToken);

        stopwatch.Stop();
        snapshot.TotalPlayerMentions = mentionCount;
        snapshot.UniquePlayersMentioned = aggregateCount;
        snapshot.ProcessedAt = DateTimeOffset.UtcNow;
        snapshot.Status = AnalysisSnapshotStatuses.Processed;
        snapshot.ProcessingDurationMs = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1);
        snapshot.CommentsPerSecond = snapshot.TotalComments == 0
            ? 0
            : Math.Round(snapshot.TotalComments / Math.Max(stopwatch.Elapsed.TotalSeconds, 0.001), 1);
        await db.SaveChangesAsync(cancellationToken);

        var topPositive = await db.SnapshotPlayerAggregates
            .AsNoTracking()
            .Include(aggregate => aggregate.Player)
            .Where(aggregate => aggregate.SnapshotId == snapshot.Id)
            .OrderByDescending(aggregate => aggregate.PositiveImpact)
            .ThenByDescending(aggregate => aggregate.MentionCount)
            .FirstOrDefaultAsync(cancellationToken);

        var topNegative = await db.SnapshotPlayerAggregates
            .AsNoTracking()
            .Include(aggregate => aggregate.Player)
            .Where(aggregate => aggregate.SnapshotId == snapshot.Id)
            .OrderBy(aggregate => aggregate.NegativeImpact)
            .ThenByDescending(aggregate => aggregate.MentionCount)
            .FirstOrDefaultAsync(cancellationToken);

        logger.LogInformation(
            "Snapshot aggregation completed. Player mentions detected: {MentionCount}. Unique players: {UniquePlayers}. Top positive impact: {TopPositive}. Top negative impact: {TopNegative}. Elapsed: {ElapsedMs}ms. Throughput: {CommentsPerSecond} comments/sec.",
            mentionCount,
            aggregateCount,
            topPositive?.Player.Name ?? "none",
            topNegative?.Player.Name ?? "none",
            snapshot.ProcessingDurationMs,
            snapshot.CommentsPerSecond);

    }

    private async Task<SnapshotCompleteness> CheckSnapshotCompletenessAsync(
        AnalysisSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        if (snapshot.TotalPosts <= 0 || snapshot.TotalComments <= 0 || snapshot.TotalPlayerMentions <= 0)
        {
            return SnapshotCompleteness.Incomplete("snapshot totals are empty");
        }

        var postCount = await db.DiscussionThreads
            .AsNoTracking()
            .CountAsync(post => post.SnapshotId == snapshot.Id, cancellationToken);
        if (postCount != snapshot.TotalPosts)
        {
            return SnapshotCompleteness.Incomplete(
                $"expected {snapshot.TotalPosts} posts, found {postCount}");
        }

        var commentCount = await db.DiscussionComments
            .AsNoTracking()
            .CountAsync(comment => comment.Post.SnapshotId == snapshot.Id, cancellationToken);
        if (commentCount != snapshot.TotalComments)
        {
            return SnapshotCompleteness.Incomplete(
                $"expected {snapshot.TotalComments} comments, found {commentCount}");
        }

        var mentionCount = await db.PlayerMentions
            .AsNoTracking()
            .CountAsync(mention => mention.SnapshotId == snapshot.Id, cancellationToken);
        if (mentionCount != snapshot.TotalPlayerMentions)
        {
            return SnapshotCompleteness.Incomplete(
                $"expected {snapshot.TotalPlayerMentions} player mentions, found {mentionCount}");
        }

        var aggregateCount = await db.SnapshotPlayerAggregates
            .AsNoTracking()
            .CountAsync(aggregate => aggregate.SnapshotId == snapshot.Id, cancellationToken);
        if (aggregateCount != snapshot.UniquePlayersMentioned)
        {
            return SnapshotCompleteness.Incomplete(
                $"expected {snapshot.UniquePlayersMentioned} player aggregates, found {aggregateCount}");
        }

        return SnapshotCompleteness.Complete;
    }

    private async Task<AnalysisSnapshot> UpsertSnapshotShellAsync(
        SnapshotSourceData source,
        CancellationToken cancellationToken)
    {
        var snapshot = await db.AnalysisSnapshots
            .FirstOrDefaultAsync(item => item.Key == source.Key, cancellationToken);

        if (snapshot is null)
        {
            snapshot = new AnalysisSnapshot
            {
                Key = source.Key,
                Name = source.Name,
                Season = source.Season,
                Week = source.Week,
                CreatedAt = DateTimeOffset.UtcNow,
                Status = AnalysisSnapshotStatuses.Pending
            };
            db.AnalysisSnapshots.Add(snapshot);
        }
        else
        {
            snapshot.Name = source.Name;
            snapshot.Season = source.Season;
            snapshot.Week = source.Week;
        }

        await db.SaveChangesAsync(cancellationToken);
        return snapshot;
    }

    private async Task RemoveAnalysisAsync(int snapshotId, CancellationToken cancellationToken)
    {
        var aggregates = await db.SnapshotPlayerAggregates
            .Where(aggregate => aggregate.SnapshotId == snapshotId)
            .ToListAsync(cancellationToken);
        db.SnapshotPlayerAggregates.RemoveRange(aggregates);

        var mentions = await db.PlayerMentions
            .Where(mention => mention.SnapshotId == snapshotId)
            .ToListAsync(cancellationToken);
        db.PlayerMentions.RemoveRange(mentions);
    }

    private async Task ReplaceSnapshotSourceDataAsync(int snapshotId, CancellationToken cancellationToken)
    {
        await RemoveAnalysisAsync(snapshotId, cancellationToken);
        var posts = await db.DiscussionThreads
            .Include(post => post.Comments)
            .Where(post => post.SnapshotId == snapshotId)
            .ToListAsync(cancellationToken);
        db.DiscussionComments.RemoveRange(posts.SelectMany(post => post.Comments));
        db.DiscussionThreads.RemoveRange(posts);

        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task ImportSourceDataAsync(
        AnalysisSnapshot snapshot,
        SnapshotSourceData source,
        CancellationToken cancellationToken)
    {
        foreach (var sourcePost in source.Posts)
        {
            var post = new DiscussionThread
            {
                SnapshotId = snapshot.Id,
                SourceId = sourcePost.SourceId,
                FeedName = sourcePost.FeedName,
                Title = sourcePost.Title,
                CreatedAt = sourcePost.CreatedAt,
                CommentCount = sourcePost.Comments.Count
            };

            db.DiscussionThreads.Add(post);
            foreach (var sourceComment in sourcePost.Comments)
            {
                db.DiscussionComments.Add(new DiscussionComment
                {
                    SourceId = sourceComment.SourceId,
                    Post = post,
                    ParentSourceId = sourceComment.ParentSourceId,
                    Body = Truncate(sourceComment.Body, 4000) ?? string.Empty,
                    CreatedAt = sourceComment.CreatedAt,
                    LikeCount = sourceComment.LikeCount
                });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<int> AnalyzeSnapshotCommentsAsync(int snapshotId, NflSlate? slate, CancellationToken cancellationToken)
    {
        var players = await db.Players
            .Include(player => player.Aliases)
            .Where(player => player.IsActive && (slate != null || player.ExternalId == null || !player.ExternalId.StartsWith("sleeper:")))
            .ToListAsync(cancellationToken);

        var comments = await db.DiscussionComments
            .Include(comment => comment.Post)
            .Where(comment => comment.Post.SnapshotId == snapshotId)
            .OrderBy(comment => comment.CreatedAt)
            .ToListAsync(cancellationToken);

        var commentsBySourceId = comments.ToDictionary(
            comment => comment.SourceId,
            comment => comment,
            StringComparer.Ordinal);
        foreach (var comment in comments) comment.ResolutionIssue = null;
        var resolutionByCommentId = new Dictionary<int, CommentTargetResolution>();
        var processingCommentIds = new HashSet<int>();
        var resolutionStats = new TargetResolutionStats(comments.Count);

        var detectedMentions = 0;
        foreach (var comment in comments)
        {
            var resolution = ResolveCommentTargets(
                comment,
                slate,
                players,
                commentsBySourceId,
                resolutionByCommentId,
                processingCommentIds,
                resolutionStats);
            if (resolution.Targets.Count == 0)
            {
                continue;
            }

            var likeWeight = likeWeightCalculator.Calculate(comment.LikeCount);
            var parentBody = !string.IsNullOrWhiteSpace(comment.ParentSourceId)
                             && commentsBySourceId.TryGetValue(comment.ParentSourceId, out var parent)
                ? parent.Body
                : null;

            foreach (var target in resolution.Targets)
            {
                var resolvedContext = targetContextBuilder.Build(
                    comment.Post.Title,
                    parentBody,
                    comment.Body,
                    target,
                    resolution.Targets);
                var match = resolvedContext.Target.ToMatch();
                var analysisContext = threadContextBuilder.Build(resolvedContext);
                var sentiment = await sentimentAnalyzer.AnalyzeAsync(
                    new TargetedSentimentRequest(
                        comment.Body,
                        analysisContext,
                        match,
                        resolvedContext.TargetText,
                        resolvedContext.Perspective,
                        target.AttributionMethod),
                    cancellationToken);
                var semanticClassification = intentClassifier.ClassifyAll(
                    comment.Body,
                    resolvedContext.TargetText,
                    match);
                var scoringDecision = sentimentScoringPolicy.Evaluate(
                    sentiment.SemanticConfidence,
                    target.Confidence);

                db.PlayerMentions.Add(new PlayerMention
                {
                    SnapshotId = snapshotId,
                    PlayerId = match.PlayerId,
                    CommentId = comment.Id,
                    CreatedAt = comment.CreatedAt,
                    RawSentimentScore = sentiment.RawSentimentScore,
                    FinalSentimentScore = sentiment.FinalSentimentScore,
                    SentimentScore = sentiment.FinalSentimentScore,
                    ModelSentimentScore = sentiment.ModelScore,
                    RuleBasedSentimentScore = sentiment.RuleBasedScore,
                    FantasyAdjustment = sentiment.FantasyAdjustment,
                    SemanticConfidence = sentiment.SemanticConfidence,
                    SentimentCategory = sentiment.SentimentCategory,
                    SentimentAnalyzer = sentiment.AnalyzerName,
                    SentimentContext = Truncate(sentiment.Context, 1200) ?? string.Empty,
                    SentimentDiagnostics = Truncate(sentiment.Diagnostics, 1000),
                    AnalysisDisposition = scoringDecision.Disposition,
                    AnalysisDispositionReason = scoringDecision.Reason,
                    MatchedAlias = Truncate(match.MatchedAlias, 160) ?? string.Empty,
                    TargetAttributionMethod = target.AttributionMethod,
                    TargetConfidence = target.Confidence,
                    TargetPerspective = resolvedContext.Perspective,
                    Intent = semanticClassification.LegacyIntent,
                    FantasyActions = SerializeLabels(semanticClassification.FantasyActions),
                    DiscussionSignals = SerializeLabels(semanticClassification.DiscussionSignals),
                    LikeCount = comment.LikeCount,
                    LikeWeight = likeWeight,
                    WeightedSentimentContribution = Math.Round(sentiment.FinalSentimentScore * likeWeight, 3)
                });
                detectedMentions++;
            }
        }

        logger.LogInformation(
            "Target resolution summary. Comments: {TotalComments}. Explicit: {Explicit}. Parent inherited: {ParentInherited}. Ancestor inherited: {AncestorInherited}. Title inherited: {ThreadTitleInherited}. Ambiguous comments: {Ambiguous}. Unresolved comments: {Unresolved}.",
            resolutionStats.TotalComments,
            resolutionStats.ExplicitTargets,
            resolutionStats.ParentInheritedTargets,
            resolutionStats.AncestorInheritedTargets,
            resolutionStats.ThreadTitleInheritedTargets,
            resolutionStats.AmbiguousComments,
            resolutionStats.UnresolvedComments);

        await db.SaveChangesAsync(cancellationToken);
        return detectedMentions;
    }

    private CommentTargetResolution ResolveCommentTargets(
        DiscussionComment comment,
        NflSlate? slate,
        IReadOnlyList<Player> players,
        IReadOnlyDictionary<string, DiscussionComment> commentsBySourceId,
        Dictionary<int, CommentTargetResolution> resolutionByCommentId,
        HashSet<int> processingCommentIds,
        TargetResolutionStats stats)
    {
        if (resolutionByCommentId.TryGetValue(comment.Id, out var cached))
        {
            return cached;
        }

        if (!processingCommentIds.Add(comment.Id))
        {
            var cycleResolution = CommentTargetResolution.Unresolved("cycle detected");
            resolutionByCommentId[comment.Id] = cycleResolution;
            TrackResolution(comment, cycleResolution, stats);
            return cycleResolution;
        }

        IReadOnlyList<ResolvedCommentTarget> parentTargets = [];
        if (!string.IsNullOrWhiteSpace(comment.ParentSourceId)
            && commentsBySourceId.TryGetValue(comment.ParentSourceId, out var parentComment))
        {
            var parentResolution = ResolveCommentTargets(
                parentComment,
                slate,
                players,
                commentsBySourceId,
                resolutionByCommentId,
                processingCommentIds,
                stats);
            if (parentResolution.UnresolvedReason is null) parentTargets = parentResolution.Targets;
        }

        var resolution = targetResolver.Resolve(new CommentTargetResolutionRequest(
            comment.SourceId,
            comment.Body,
            comment.Post.Title,
            players,
            parentTargets,
            slate?.TeamsAt(comment.CreatedAt),
            slate?.TeamNames));

        resolutionByCommentId[comment.Id] = resolution;
        processingCommentIds.Remove(comment.Id);
        TrackResolution(comment, resolution, stats);
        return resolution;
    }

    private void TrackResolution(
        DiscussionComment comment,
        CommentTargetResolution resolution,
        TargetResolutionStats stats)
    {
        if (resolution.UnresolvedReason?.Contains("ambiguous", StringComparison.OrdinalIgnoreCase) == true)
        {
            comment.ResolutionIssue = resolution.UnresolvedReason + " — " + string.Join(", ", resolution.CandidateNames);
        }
        if (resolution.Targets.Count == 0)
        {
            if (resolution.UnresolvedReason?.Contains("ambiguous", StringComparison.OrdinalIgnoreCase) == true)
            {
                stats.AmbiguousComments++;
            }
            else
            {
                stats.UnresolvedComments++;
            }

            logger.LogDebug(
                "Skipped comment {CommentId}. Reason: {Reason}. Candidates: {Candidates}.",
                comment.SourceId,
                resolution.UnresolvedReason,
                string.Join(", ", resolution.CandidateNames));
            return;
        }

        foreach (var target in resolution.Targets)
        {
            stats.CountTarget(target.AttributionMethod);
            logger.LogDebug(
                "Resolved comment {CommentId}. Target: {Target}. Method: {Method}. Confidence: {Confidence}.",
                comment.SourceId,
                target.PlayerName,
                target.AttributionMethod,
                target.Confidence);
        }
    }

    private async Task<int> AggregateSnapshotAsync(int snapshotId, CancellationToken cancellationToken)
    {
        var mentions = await db.PlayerMentions
            .AsNoTracking()
            .Where(mention => mention.SnapshotId == snapshotId)
            .ToListAsync(cancellationToken);

        var totalMentions = Math.Max(1, mentions.Count);
        var grouped = mentions
            .GroupBy(mention => mention.PlayerId)
            .ToList();

        foreach (var group in grouped)
        {
            var playerMentions = group.ToList();
            var scoredMentions = playerMentions
                .Where(sentimentScoringPolicy.CanScore)
                .ToList();
            var hasScoredSentiment = scoredMentions.Count > 0;
            var totalLikeWeight = scoredMentions.Sum(mention => mention.LikeWeight);
            var sampleConfidence = SampleConfidenceCalculator.Calculate(scoredMentions.Count, totalLikeWeight);
            var positiveImpact = scoredMentions
                .Where(mention => mention.FinalSentimentScore > 0)
                .Sum(mention => mention.FinalSentimentScore * mention.LikeWeight);
            var negativeImpact = scoredMentions
                .Where(mention => mention.FinalSentimentScore < 0)
                .Sum(mention => mention.FinalSentimentScore * mention.LikeWeight);

            db.SnapshotPlayerAggregates.Add(new SnapshotPlayerAggregate
            {
                SnapshotId = snapshotId,
                PlayerId = group.Key,
                MentionCount = playerMentions.Count,
                ScoredMentionCount = scoredMentions.Count,
                MentionOnlyCount = playerMentions.Count - scoredMentions.Count,
                SentimentCoverage = Math.Round(scoredMentions.Count / (double)playerMentions.Count, 3),
                HasScoredSentiment = hasScoredSentiment,
                PositiveCount = scoredMentions.Count(mention => mention.SentimentCategory == SentimentCategories.Positive),
                NegativeCount = scoredMentions.Count(mention => mention.SentimentCategory == SentimentCategories.Negative),
                NeutralCount = scoredMentions.Count(mention => mention.SentimentCategory == SentimentCategories.Neutral),
                RawSentimentScore = hasScoredSentiment
                    ? Math.Round(scoredMentions.Average(mention => mention.RawSentimentScore), 3)
                    : 0,
                SentimentScore = hasScoredSentiment
                    ? Math.Round(scoredMentions.Average(mention => mention.FinalSentimentScore), 3)
                    : 0,
                CommunitySentimentScore = totalLikeWeight == 0
                    ? 0
                    : Math.Round(scoredMentions.Sum(mention => mention.WeightedSentimentContribution) / totalLikeWeight, 3),
                TotalLikes = playerMentions.Sum(mention => mention.LikeCount),
                TotalLikeWeight = Math.Round(totalLikeWeight, 3),
                AverageLikeWeight = hasScoredSentiment
                    ? Math.Round(scoredMentions.Average(mention => mention.LikeWeight), 3)
                    : 0,
                SampleStrengthScore = sampleConfidence.SampleStrengthScore,
                Confidence = sampleConfidence.Confidence,
                AddCount = CountAction(playerMentions, FantasyActions.Add),
                DropCount = CountAction(playerMentions, FantasyActions.Drop),
                StartCount = CountAction(playerMentions, FantasyActions.Start),
                SitCount = CountAction(playerMentions, FantasyActions.Sit),
                BuyCount = CountAction(playerMentions, FantasyActions.Buy),
                SellCount = CountAction(playerMentions, FantasyActions.Sell),
                HoldCount = CountAction(playerMentions, FantasyActions.Hold),
                InjuryCount = CountSignal(playerMentions, FantasyDiscussionSignals.Injury),
                HypeCount = 0,
                PanicCount = 0,
                DiscussionShare = Math.Round(playerMentions.Count / (double)totalMentions, 4),
                PositiveImpact = Math.Round(positiveImpact, 3),
                NegativeImpact = Math.Round(negativeImpact, 3),
                NetImpact = Math.Round(positiveImpact + negativeImpact, 3),
                ImpactScore = Math.Round(Math.Abs(positiveImpact) + Math.Abs(negativeImpact), 3)
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        return grouped.Count;
    }

    private static int CountAction(IEnumerable<PlayerMention> mentions, string action)
    {
        return mentions.Count(mention => HasLabel(mention.FantasyActions, action));
    }

    private static int CountSignal(IEnumerable<PlayerMention> mentions, string signal)
    {
        return mentions.Count(mention => HasLabel(mention.DiscussionSignals, signal));
    }

    private static bool HasLabel(string labels, string expected)
    {
        return labels
            .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(expected, StringComparer.OrdinalIgnoreCase);
    }

    private static string SerializeLabels(IEnumerable<string> labels)
    {
        return string.Join('|', labels);
    }

    private static string? Truncate(string? value, int maxLength)
    {
        return string.IsNullOrEmpty(value) || value.Length <= maxLength
            ? value
            : value[..maxLength];
    }

    private sealed class TargetResolutionStats(int totalComments)
    {
        public int TotalComments { get; } = totalComments;
        public int ExplicitTargets { get; private set; }
        public int ParentInheritedTargets { get; private set; }
        public int AncestorInheritedTargets { get; private set; }
        public int ThreadTitleInheritedTargets { get; private set; }
        public int AmbiguousComments { get; set; }
        public int UnresolvedComments { get; set; }

        public void CountTarget(string attributionMethod)
        {
            switch (attributionMethod)
            {
                case TargetAttributionMethods.Explicit:
                case TargetAttributionMethods.TeamContext:
                case TargetAttributionMethods.GameWindow:
                    ExplicitTargets++;
                    break;
                case TargetAttributionMethods.ParentInherited:
                    ParentInheritedTargets++;
                    break;
                case TargetAttributionMethods.AncestorInherited:
                    AncestorInheritedTargets++;
                    break;
                case TargetAttributionMethods.ThreadTitleInherited:
                    ThreadTitleInheritedTargets++;
                    break;
            }
        }
    }

    private sealed record SnapshotCompleteness(bool IsComplete, string Reason)
    {
        public static SnapshotCompleteness Complete { get; } = new(true, "complete");

        public static SnapshotCompleteness Incomplete(string reason)
        {
            return new SnapshotCompleteness(false, reason);
        }
    }
}
