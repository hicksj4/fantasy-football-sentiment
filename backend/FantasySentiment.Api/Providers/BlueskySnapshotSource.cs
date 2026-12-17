using System.Net;
using System.Text.Json;
using FantasySentiment.Api.Data;
using FantasySentiment.Api.Options;
using FantasySentiment.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FantasySentiment.Api.Providers;

public sealed class SnapshotSource(BlueskySnapshotSource bluesky, NflSchedule schedule,
    FantasySentimentDbContext db, JsonSnapshotSource fixtures) : ISnapshotSource
{
    public async Task<string> ResolveKeyAsync(string key, CancellationToken cancellationToken) =>
        key == BlueskySnapshotSource.Key ? (await schedule.LatestAsync(cancellationToken)).Key : key;

    public async Task<SnapshotSourceData> LoadAsync(string key, CancellationToken cancellationToken)
    {
        key = await ResolveKeyAsync(key, cancellationToken);
        if (!key.StartsWith(NflWeek.Prefix, StringComparison.Ordinal))
            return await fixtures.LoadAsync(key, cancellationToken);

        var slate = await schedule.LoadAsync(NflWeek.Parse(key), cancellationToken);
        // The feeds can age out Thursday's posts before Sunday. Recheck previously
        // sampled text against the current play times and grace period on each refresh.
        var saved = await db.DiscussionComments.AsNoTracking()
            .Where(c => c.Post.Snapshot!.Key == key)
            .Select(c => new SampledPost(c.Post.SourceId, c.Post.FeedName,
                new SnapshotSourceComment(c.SourceId, c.ParentSourceId, c.CreatedAt, c.LikeCount, c.Body)))
            .ToListAsync(cancellationToken);
        return await bluesky.LoadAsync(slate, saved, cancellationToken);
    }
}

public sealed record SampledPost(string Root, string Feed, SnapshotSourceComment Comment);

public sealed class BlueskyCollectionException(string message) : Exception(message);

public sealed class BlueskySnapshotSource(
    HttpClient http,
    IOptions<BlueskyOptions> options,
    ILogger<BlueskySnapshotSource> logger)
{
    public const string Key = "bluesky";
    private readonly BlueskyOptions _options = options.Value;

    public async Task<SnapshotSourceData> LoadAsync(NflSlate slate, IReadOnlyList<SampledPost> saved,
        CancellationToken cancellationToken)
    {
        var posts = new Dictionary<string, SampledPost>(StringComparer.Ordinal);
        var roots = new Dictionary<string, (string Feed, DateOnly Day)>(StringComparer.Ordinal);
        var earlierRoots = new Dictionary<string, string>(StringComparer.Ordinal);
        var firstKickoff = slate.Games.Min(game => game.Kickoff);
        var failed = 0;
        foreach (var (name, uri) in _options.Feeds)
        {
            var cursors = new HashSet<string>(StringComparer.Ordinal);
            var olderPages = 0;
            string? cursor = null;
            for (var page = 0; page < _options.MaxPagesPerFeed; page++)
            {
                var path = $"app.bsky.feed.getFeed?feed={Uri.EscapeDataString(uri)}&limit={_options.PageSize}";
                if (cursor is not null)
                {
                    path += $"&cursor={Uri.EscapeDataString(cursor)}";
                }

                var result = await ReadAsync<FeedPage>(path, name, cancellationToken);
                if (result?.Feed is null)
                {
                    failed++;
                    break;
                }

                foreach (var item in result.Feed)
                {
                    // Filter each timestamp independently, even if a different item surfaced it.
                    var included = Add(item.Post, name);
                    Add(item.Reply?.Root, name);
                    Add(item.Reply?.Parent, name);
                    if (item.Post is not { Record: { } record } post || !ValidPostUri(RootUri(post))) continue;
                    if (included && (post.ReplyCount > 0 || record.Reply is not null))
                    {
                        var game = slate.Games.First(g => g.Contains(record.CreatedAt));
                        roots.TryAdd(RootUri(post), (name, NflSlate.GameDate(game.Kickoff)));
                    }
                    else if (post.ReplyCount > 0 && slate.Games.Any(game => record.CreatedAt < game.Kickoff))
                    {
                        // A pregame thread can contain eligible replies. Give known game posts priority.
                        earlierRoots.TryAdd(RootUri(post), name);
                    }
                }

                cursor = result.Cursor;
                if (result.Feed.Count == 0 || string.IsNullOrEmpty(cursor) || !cursors.Add(cursor)) break;
                // Allow an out-of-order page on ranked feeds before stopping at older history.
                olderPages = result.Feed.All(item => item.Post?.Record?.CreatedAt < firstKickoff)
                    ? olderPages + 1 : 0;
                if (olderPages == 2) break;
            }
        }

        // Share the reply budget across both feeds and game days.
        var candidates = roots.GroupBy(root => root.Value)
            .SelectMany(feed => feed.Select((root, index) => (root, index)))
            .OrderBy(item => item.index)
            .Select(item => (item.root.Key, item.root.Value.Feed))
            .Concat(earlierRoots.Where(pair => !roots.ContainsKey(pair.Key)).Select(pair => (pair.Key, pair.Value)))
            .Take(_options.MaxThreads);
        foreach (var (root, name) in candidates)
        {
            var path = $"app.bsky.feed.getPostThread?uri={Uri.EscapeDataString(root)}&depth={_options.ReplyDepth}&parentHeight=0";
            var result = await ReadAsync<ThreadResponse>(path, name, cancellationToken);
            if (result?.Thread?.Post?.Uri != root)
            {
                failed++;
                continue;
            }

            Visit(result.Thread, name);
        }

        if (posts.Count == 0)
        {
            throw new BlueskyCollectionException(
                $"No new feed sample was available during games or within {slate.PostgameMinutes} minutes after " +
                $"{slate.Week.Label} games. The feeds may no longer reach those dates. Saved data was kept.");
        }

        var collected = posts.Count;
        foreach (var item in saved)
        {
            if (slate.Contains(item.Comment.CreatedAt)) posts.TryAdd(item.Comment.SourceId, item);
        }

        var threads = posts.Values.GroupBy(item => item.Root, StringComparer.Ordinal)
            .Select(group =>
            {
                var ids = group.Select(item => item.Comment.SourceId).ToHashSet(StringComparer.Ordinal);
                var comments = group.Select(item =>
                {
                    var comment = item.Comment;
                    var parent = comment.ParentSourceId;
                    // Missing, blocked or out-of-window parents cannot support attribution.
                    return parent is not null && parent != comment.SourceId && ids.Contains(parent)
                        ? comment : comment with { ParentSourceId = null };
                }).OrderBy(item => item.CreatedAt).ToList();

                // Bluesky posts have no title. The root text is already a scored comment.
                return new SnapshotSourcePost(group.Key, "Bluesky conversation", comments[0].CreatedAt,
                    comments, group.First().Feed);
            }).ToList();

        var replies = posts.Values.Count(item => item.Root != item.Comment.SourceId);
        logger.LogInformation(
            "Bluesky sample: {Posts} unique posts ({Collected} fetched), {Replies} replies, {Threads} conversations, {Failures} unavailable requests.",
            posts.Count, collected, replies, threads.Count, failed);
        var label = slate.Describe(posts.Values.Select(item => item.Comment.CreatedAt), failed > 0);
        return new SnapshotSourceData(slate.Week.Key, label, slate.Week.Season, slate.Week.Number, threads);

        bool Add(PostView? post, string feed)
        {
            if (post?.Record is not { } record || string.IsNullOrWhiteSpace(record.Text)
                || !slate.Contains(record.CreatedAt) || !ValidPostUri(post.Uri)
                || !ValidPostUri(RootUri(post)))
            {
                return false;
            }

            var comment = new SnapshotSourceComment(post.Uri!, record.Reply?.Parent?.Uri,
                record.CreatedAt.ToUniversalTime(), Math.Max(0, post.LikeCount), record.Text.Trim());
            posts.TryAdd(post.Uri!, new SampledPost(RootUri(post), feed, comment));
            return true;
        }

        void Visit(ThreadView node, string feed)
        {
            Add(node.Post, feed);
            foreach (var reply in node.Replies ?? []) Visit(reply, feed);
        }
    }

    private async Task<T?> ReadAsync<T>(string path, string feed, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            return await http.GetFromJsonAsync<T>(path, cancellationToken);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new BlueskyCollectionException("Bluesky rate limit reached. Wait before retrying the collection.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not fetch a Bluesky page or thread from {Feed}.", feed);
            return null;
        }
    }

    private static bool ValidPostUri(string? value) =>
        value is { Length: <= 2048 } && value.StartsWith("at://did:", StringComparison.Ordinal)
            && value.Contains("/app.bsky.feed.post/", StringComparison.Ordinal);

    private static string RootUri(PostView post) => post.Record?.Reply?.Root?.Uri ?? post.Uri!;

    private sealed record FeedPage(List<FeedItem>? Feed, string? Cursor);
    private sealed record FeedItem(PostView? Post, ReplyContext? Reply);
    private sealed record ReplyContext(PostView? Root, PostView? Parent);
    private sealed record ThreadResponse(ThreadView? Thread);
    private sealed record ThreadView(PostView? Post, List<ThreadView>? Replies);
    private sealed record PostView(string? Uri, PostRecord? Record, int LikeCount, int ReplyCount);
    private sealed record PostRecord(string? Text, DateTimeOffset CreatedAt, ReplyRef? Reply);
    private sealed record ReplyRef(Reference? Root, Reference? Parent);
    private sealed record Reference(string? Uri);
}
