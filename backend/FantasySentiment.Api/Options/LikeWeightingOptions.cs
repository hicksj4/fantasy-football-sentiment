namespace FantasySentiment.Api.Options;

public sealed class LikeWeightingOptions
{
    public double LogDivisor { get; set; } = 2.0;
    public double MaximumWeight { get; set; } = 6.0;
}
