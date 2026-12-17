namespace FantasySentiment.Api.Options;

public sealed class BlueskyOptions
{
    public Dictionary<string, string> Feeds { get; set; } = [];
    public int LookbackHours { get; set; } = 72;
    public int PageSize { get; set; } = 25;
    public int MaxPagesPerFeed { get; set; } = 1;
    public int MaxThreads { get; set; } = 12;
    public int ReplyDepth { get; set; } = 3;
}
