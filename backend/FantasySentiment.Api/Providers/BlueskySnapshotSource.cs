using System.Globalization;
using System.Net;
using System.Text.Json;
using FantasySentiment.Api.Options;
using FantasySentiment.Api.Services;
using Microsoft.Extensions.Options;

namespace FantasySentiment.Api.Providers;

public sealed class SnapshotSource(BlueskySnapshotSource bluesky, JsonSnapshotSource fixtures) : ISnapshotSource
{
    public Task<SnapshotSourceData> LoadAsync(string key, CancellationToken cancellationToken) =>
        key == BlueskySnapshotSource.Key
            ? bluesky.LoadAsync(cancellationToken)
            : fixtures.LoadAsync(key, cancellationToken);
}

public sealed class BlueskyCollectionException(string message) : Exception(message);

public sealed class BlueskySnapshotSource(
    HttpClient http,
    IOptions<BlueskyOptions> options,
    ILogger<BlueskySnapshotSource> logger)
{
    public const string Key = "bluesky";
    private readonly BlueskyOptions _options = options.Value;

    public async Task<SnapshotSourceData> LoadAsync(CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var cutoff = now.AddHours(-_options.LookbackHours);
        var posts = new Dictionary<string, Entry>(StringComparer.Ordinal);
        var roots = new Dictionary<string, string>(StringComparer.Ordinal);
        var failed = 0;
        foreach (var (name, uri) in _options.Feeds)
        {
            var cursors = new HashSet<string>(StringComparer.Ordinal);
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
                    if (!Add(item.Post, name)) continue;

                    // A feed can show a reply without showing its parent as a separate item.
                    Add(item.Reply?.Root, name);
                    Add(item.Reply?.Parent, name);
                    if (item.Post!.ReplyCount > 0 || item.Post.Record?.Reply is not null)
                    {
                        roots.TryAdd(RootUri(item.Post), name);
                    }
                }

                cursor = result.Cursor;
                if (string.IsNullOrEmpty(cursor) || !cursors.Add(cursor)) break;
            }
        }

        // Share the reply budget across feeds so the first busy feed cannot consume every slot.
        var candidates = roots.GroupBy(root => root.Value)
            .SelectMany(feed => feed.Select((root, index) => (root, index)))
            .OrderBy(item => item.index)
            .Take(_options.MaxThreads)
            .Select(item => item.root);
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
                "No public Bluesky text was available in the requested window. Check the feeds and lookback, then retry.");
        }

        var threads = posts.Values.GroupBy(item => RootUri(item.Post), StringComparer.Ordinal)
            .Select(group =>
            {
                var ids = group.Select(item => item.Post.Uri!).ToHashSet(StringComparer.Ordinal);
                var comments = group.Select(item =>
                {
                    var post = item.Post;
                    var parent = post.Record!.Reply?.Parent?.Uri;
                    // Missing, blocked or out-of-window parents cannot support attribution.
                    return new SnapshotSourceComment(post.Uri!,
                        parent is not null && parent != post.Uri && ids.Contains(parent) ? parent : null,
                        post.Record.CreatedAt.ToUniversalTime(), Math.Max(0, post.LikeCount), post.Record.Text!.Trim());
                }).OrderBy(item => item.CreatedAt).ToList();

                // Bluesky posts have no title. The root text is already a scored comment.
                return new SnapshotSourcePost(group.Key, "Bluesky conversation", comments[0].CreatedAt,
                    comments, group.First().Feed);
            }).ToList();

        var replies = posts.Values.Count(item => item.Post.Record!.Reply is not null);
        logger.LogInformation(
            "Bluesky sample: {Posts} unique posts including {Replies} replies, {Threads} conversations, {Failures} unavailable requests.",
            posts.Count, replies, threads.Count, failed);
        var nameSuffix = failed > 0 ? " (partial)" : "";
        return new SnapshotSourceData(Key, $"Bluesky · last {_options.LookbackHours} hours{nameSuffix}",
            ISOWeek.GetYear(now.UtcDateTime), ISOWeek.GetWeekOfYear(now.UtcDateTime), threads);

        bool Add(PostView? post, string feed)
        {
            if (post?.Record is not { } record || string.IsNullOrWhiteSpace(record.Text)
                || record.CreatedAt < cutoff || record.CreatedAt > now || !ValidPostUri(post.Uri)
                || !ValidPostUri(RootUri(post)))
            {
                return false;
            }

            posts.TryAdd(post.Uri!, new Entry(post, feed));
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

    private sealed record Entry(PostView Post, string Feed);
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
