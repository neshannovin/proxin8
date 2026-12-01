namespace FlowProxy.Core.Behaviour;

/// <summary>
/// Generates Poisson-distributed arrival offsets so worker starts are not synchronized.
/// </summary>
public static class Pacing
{
    /// <summary>
    /// Computes an exponentially distributed inter-arrival delay (Poisson process) in milliseconds.
    /// </summary>
    public static int NextPoissonDelayMs(double meanMs, Random rng)
    {
        if (meanMs <= 0)
        {
            return 0;
        }

        double u = 1.0 - rng.NextDouble(); // (0, 1]
        double delay = -Math.Log(u) * meanMs;
        return Math.Clamp((int)Math.Round(delay), 50, (int)(meanMs * 5));
    }
}
