namespace FantasySentiment.Api.Domain;

public sealed class DiscussionThread
{
    public int Id { get; set; }
    public int? SnapshotId { get; set; }
    public required string SourceId { get; set; }
    public required string FeedName { get; set; }
    public required string Title { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public int CommentCount { get; set; }

    public AnalysisSnapshot? Snapshot { get; set; }
    public List<DiscussionComment> Comments { get; set; } = [];
}
