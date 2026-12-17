namespace FantasySentiment.Api.Domain;

public sealed class DiscussionComment
{
    public int Id { get; set; }
    public required string SourceId { get; set; }
    public int PostId { get; set; }
    public string? ParentSourceId { get; set; }
    public required string Body { get; set; }
    public string? ResolutionIssue { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public int LikeCount { get; set; }

    public DiscussionThread Post { get; set; } = null!;
    public List<PlayerMention> PlayerMentions { get; set; } = [];
}
