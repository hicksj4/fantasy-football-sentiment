using FantasySentiment.Api.Options;
using Microsoft.Extensions.Options;

namespace FantasySentiment.Api.Services;

public sealed class LikeWeightCalculator(IOptions<LikeWeightingOptions> options)
{
    public LikeWeightCalculator()
        : this(Microsoft.Extensions.Options.Options.Create(new LikeWeightingOptions()))
    {
    }

    public double Calculate(int likeCount)
    {
        if (likeCount <= 1)
        {
            return 1;
        }

        var weight = 1.0 + Math.Log(likeCount) / options.Value.LogDivisor;
        return Math.Round(Math.Clamp(weight, 1, options.Value.MaximumWeight), 3);
    }
}
