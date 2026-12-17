using FantasySentiment.Api.Providers;

namespace FantasySentiment.Api.Services;

public sealed record SnapshotSourceData(
    string Key,
    string Name,
    int Season,
    int Week,
    IReadOnlyList<SnapshotSourcePost> Posts,
    NflSlate? Slate = null);

public sealed record SnapshotSourcePost(
    string SourceId,
    string Title,
    DateTimeOffset CreatedAt,
    IReadOnlyList<SnapshotSourceComment> Comments,
    string FeedName = "Synthetic");

public sealed record SnapshotSourceComment(
    string SourceId,
    string? ParentSourceId,
    DateTimeOffset CreatedAt,
    int LikeCount,
    string Body);

public interface ISnapshotSource
{
    Task<string> ResolveKeyAsync(string key, CancellationToken cancellationToken) => Task.FromResult(key);
    Task<SnapshotSourceData> LoadAsync(string key, CancellationToken cancellationToken);
}
