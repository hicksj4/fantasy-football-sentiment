using System.Text.Json;
using FantasySentiment.Api.Options;
using Microsoft.Extensions.Options;

namespace FantasySentiment.Api.Services;

public sealed class JsonSnapshotSource(
    IWebHostEnvironment environment,
    IOptions<SnapshotProcessingOptions> options,
    ILogger<JsonSnapshotSource> logger) : ISnapshotSource
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly SnapshotProcessingOptions _options = options.Value;

    public async Task<SnapshotSourceData> LoadAsync(string key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_'))
        {
            throw new FileNotFoundException("Invalid snapshot key.");
        }

        var path = ResolvePath(key);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Snapshot fixture '{key}' was not found at '{path}'.", path);
        }

        logger.LogInformation("Loading snapshot {SnapshotKey} from {Path}.", key, path);

        await using var stream = File.OpenRead(path);
        SnapshotFixture? fixture;
        try
        {
            fixture = await JsonSerializer.DeserializeAsync<SnapshotFixture>(stream, JsonOptions, cancellationToken);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Snapshot fixture '{key}' is not valid JSON: {ex.Message}", ex);
        }

        if (fixture is null)
        {
            throw new InvalidOperationException($"Snapshot fixture '{key}' is empty.");
        }

        var source = new SnapshotSourceData(
            fixture.Key?.Trim() ?? string.Empty,
            fixture.Name?.Trim() ?? string.Empty,
            fixture.Season,
            fixture.Week,
            fixture.Posts
                .Select(post => new SnapshotSourcePost(
                    post.SourceId?.Trim() ?? string.Empty,
                    post.Title?.Trim() ?? string.Empty,
                    post.CreatedAt,
                    post.Comments
                        .Select(comment => new SnapshotSourceComment(
                            comment.SourceId?.Trim() ?? string.Empty,
                            string.IsNullOrWhiteSpace(comment.ParentSourceId) ? null : comment.ParentSourceId.Trim(),
                            comment.CreatedAt,
                            comment.LikeCount,
                            comment.Body?.Trim() ?? string.Empty))
                        .ToList(),
                    post.FeedName?.Trim() ?? "Synthetic"))
                .ToList());

        Validate(source, key);
        return source;
    }

    private string ResolvePath(string key)
    {
        var relativeDirectory = _options.FixtureDirectory.Replace('/', Path.DirectorySeparatorChar);
        return Path.Combine(environment.ContentRootPath, relativeDirectory, $"{key}.json");
    }

    private static void Validate(SnapshotSourceData snapshot, string requestedKey)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(snapshot.Key))
        {
            errors.Add("Snapshot key is required.");
        }
        else if (!snapshot.Key.Equals(requestedKey, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"Snapshot key '{snapshot.Key}' does not match requested key '{requestedKey}'.");
        }

        if (string.IsNullOrWhiteSpace(snapshot.Name))
        {
            errors.Add("Snapshot name is required.");
        }

        if (snapshot.Season <= 0)
        {
            errors.Add("Snapshot season must be a positive year.");
        }

        if (snapshot.Week <= 0)
        {
            errors.Add("Snapshot week must be positive.");
        }

        if (snapshot.Posts.Count == 0)
        {
            errors.Add("Snapshot must contain at least one post.");
        }

        var postIds = new HashSet<string>(StringComparer.Ordinal);
        var commentIds = new HashSet<string>(StringComparer.Ordinal);
        var commentsByPost = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        foreach (var post in snapshot.Posts)
        {
            if (string.IsNullOrWhiteSpace(post.SourceId))
            {
                errors.Add("Every post must have a sourceId.");
                continue;
            }

            if (!postIds.Add(post.SourceId))
            {
                errors.Add($"Duplicate post sourceId '{post.SourceId}'.");
            }

            if (string.IsNullOrWhiteSpace(post.Title))
            {
                errors.Add($"Post '{post.SourceId}' must have a title.");
            }

            if (string.IsNullOrWhiteSpace(post.FeedName))
            {
                errors.Add($"Post '{post.SourceId}' must have a feedName.");
            }

            if (post.Comments.Count == 0)
            {
                errors.Add($"Post '{post.SourceId}' must contain at least one comment.");
            }

            var postCommentIds = new HashSet<string>(StringComparer.Ordinal);
            commentsByPost[post.SourceId] = postCommentIds;

            foreach (var comment in post.Comments)
            {
                if (string.IsNullOrWhiteSpace(comment.SourceId))
                {
                    errors.Add($"Post '{post.SourceId}' contains a comment without a sourceId.");
                    continue;
                }

                if (!commentIds.Add(comment.SourceId))
                {
                    errors.Add($"Duplicate comment sourceId '{comment.SourceId}'.");
                }

                if (comment.LikeCount < 0)
                {
                    errors.Add($"Comment '{comment.SourceId}' has a negative like count.");
                }

                postCommentIds.Add(comment.SourceId);

                if (string.IsNullOrWhiteSpace(comment.Body))
                {
                    errors.Add($"Comment '{comment.SourceId}' must have a body.");
                }
            }
        }

        foreach (var post in snapshot.Posts)
        {
            if (!commentsByPost.TryGetValue(post.SourceId, out var validParentIds)) continue;
            foreach (var comment in post.Comments.Where(comment => !string.IsNullOrWhiteSpace(comment.ParentSourceId)))
            {
                if (!validParentIds.Contains(comment.ParentSourceId!))
                {
                    errors.Add(
                        $"Comment '{comment.SourceId}' references parent '{comment.ParentSourceId}', which is not in post '{post.SourceId}'.");
                }
            }
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"Snapshot fixture '{requestedKey}' failed validation: {string.Join(" ", errors)}");
        }
    }

    private sealed record SnapshotFixture(
        string? Key,
        string? Name,
        int Season,
        int Week,
        IReadOnlyList<SnapshotPostFixture> Posts)
    {
        public IReadOnlyList<SnapshotPostFixture> Posts { get; init; } = Posts ?? [];
    }

    private sealed record SnapshotPostFixture(
        string? SourceId,
        string? FeedName,
        string? Title,
        DateTimeOffset CreatedAt,
        IReadOnlyList<SnapshotCommentFixture> Comments)
    {
        public IReadOnlyList<SnapshotCommentFixture> Comments { get; init; } = Comments ?? [];
    }

    private sealed record SnapshotCommentFixture(
        string? SourceId,
        string? ParentSourceId,
        DateTimeOffset CreatedAt,
        int LikeCount,
        string? Body);
}
