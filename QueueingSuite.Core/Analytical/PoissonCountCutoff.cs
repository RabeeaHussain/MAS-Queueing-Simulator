namespace QueueingSuite.Core.Analytical;

/// <summary>Finds a finite Poisson-count cutoff whose cumulative probability is near one.</summary>
public static class PoissonCountCutoff
{
    /// <summary>
    /// Returns the number of customer rows needed so P(N &lt; rows) reaches the target,
    /// treating the supplied arrival rate as the Poisson mean over one time unit.
    /// </summary>
    public static int CustomerRows(double mean, double target = 0.99)
    {
        if (!double.IsFinite(mean) || mean < 0)
            throw new ArgumentOutOfRangeException(nameof(mean), "Poisson mean must be finite and non-negative.");
        if (!double.IsFinite(target) || target <= 0 || target >= 1)
            throw new ArgumentOutOfRangeException(nameof(target), "Cumulative probability target must be between 0 and 1.");
        if (mean == 0) return 1;

        // The exact recurrence starts at P(N=0). For very large means this underflows,
        // so use a conservative normal-tail estimate and let normal input limits apply.
        if (mean > 700)
            return (int)Math.Min(int.MaxValue, Math.Ceiling(mean + 2.6 * Math.Sqrt(mean) + 2));

        double probability = Math.Exp(-mean);
        double cumulative = probability;
        int k = 0;
        while (cumulative < target && k < 2_000_000)
        {
            k++;
            probability *= mean / k;
            cumulative += probability;
        }

        // The table's first row represents count zero, while customer rows are numbered from one.
        return k + 1;
    }
}
