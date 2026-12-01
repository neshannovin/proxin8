using FlowProxy.Core.Models;

namespace FlowProxy.Core.Pool;

/// <summary>
/// Computes 0..100 quality scores for validated proxies.
/// </summary>
public static class Scorer
{
    /// <summary>
    /// Scores a proxy based on anonymity, ASN type, median latency, success rate, and ban rate.
    /// </summary>
    public static int Score(ValidationReport report)
    {
        double score = 40.0;

        if (report.Anonymity == AnonymityLevel.Elite)
        {
            score += 15.0;
        }

        score += report.Geo.AsnType switch
        {
            AsnType.Mobile => 12.0,
            AsnType.Isp => 6.0,
            _ => 0.0
        };

        if (report.LatencyMs < 300)
        {
            score += 10.0;
        }
        else if (report.LatencyMs < 1500)
        {
            score -= 10.0;
        }
        else
        {
            score -= 25.0;
        }

        score += report.SuccessRate * 20.0;
        score -= report.BanRate * 25.0;

        int rounded = (int)Math.Round(score, MidpointRounding.AwayFromZero);
        return Math.Clamp(rounded, 0, 100);
    }
}
