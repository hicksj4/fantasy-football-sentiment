namespace FantasySentiment.Api.Options;

public sealed class BlueskyOptions
{
    public Dictionary<string, string> Feeds { get; set; } = [];
    public int PostgameMinutes { get; set; } = 180;
    public int PageSize { get; set; } = 100;
    public int MaxPagesPerFeed { get; set; } = 40;
    public int MaxThreads { get; set; } = 12;
    public int ReplyDepth { get; set; } = 3;
}
