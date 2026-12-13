using MathNet.Numerics.Distributions;

namespace QueueingSuite.Core.Analytical;

/// <summary>Finds a finite Poisson-count cutoff whose cumulative probability is near one.</summary>
public static class PoissonCountCutoff
{
    public const double DefaultTargetProbability = 0.999999;

    /// <summary>
    /// Returns the cumulative probability covered by the supplied number of rows:
    /// P(N &lt; rows) for a Poisson random variable with the given mean.
    /// </summary>
    public static double CumulativeProbability(double mean, int rows)
    {
        if (!double.IsFinite(mean) || mean < 0)
            throw new ArgumentOutOfRangeException(nameof(mean), "Poisson mean must be finite and non-negative.");
        if (rows < 1)
            throw new ArgumentOutOfRangeException(nameof(rows), "At least one row is required.");

        return mean == 0 ? 1 : Poisson.CDF(mean, rows - 1);
    }

    /// <summary>
    /// Returns the number of customer rows needed so P(N &lt; rows) reaches the target,
    /// treating the supplied arrival rate as the Poisson mean over one time unit.
    /// </summary>
    public static int CustomerRows(double mean, double target = DefaultTargetProbability)
    {
        if (!double.IsFinite(mean) || mean < 0)
            throw new ArgumentOutOfRangeException(nameof(mean), "Poisson mean must be finite and non-negative.");
        if (!double.IsFinite(target) || target <= 0 || target >= 1)
            throw new ArgumentOutOfRangeException(nameof(target), "Cumulative probability target must be between 0 and 1.");
        if (mean == 0) return 1;

        // For very large means, use the stable distribution CDF and binary search.
        if (mean > 700)
        {
            if (mean >= int.MaxValue) return int.MaxValue;

            int lower = -1;
            int upper = (int)Math.Ceiling(mean);
            long step = Math.Max(1L, (long)Math.Ceiling(Math.Sqrt(mean)));
            while (Poisson.CDF(mean, upper) < target)
            {
                lower = upper;
                long next = Math.Min((long)int.MaxValue - 1, upper + step);
                if (next <= upper) return int.MaxValue;
                upper = (int)next;
                step = Math.Min(step * 2, int.MaxValue);
            }

            while ((long)upper - lower > 1)
            {
                int middle = (int)(((long)lower + upper) / 2);
                if (Poisson.CDF(mean, middle) >= target) upper = middle;
                else lower = middle;
            }

            return upper == int.MaxValue ? int.MaxValue : upper + 1;
        }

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
