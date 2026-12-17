namespace FantasySentiment.Api.Options;

public sealed class DashboardHighlightOptions
{
    public int MinimumMentions { get; set; } = 2;
    public double MinimumSampleStrength { get; set; }
    public bool ExcludeLowConfidence { get; set; }
    public double MinimumAbsoluteSentimentChange { get; set; } = 0.05;
    public int CommentExcerptLength { get; set; } = 190;
}
