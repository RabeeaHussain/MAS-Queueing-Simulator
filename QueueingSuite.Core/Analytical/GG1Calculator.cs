using QueueingSuite.Core.Models;
using static QueueingSuite.Core.Models.Fmt;

namespace QueueingSuite.Core.Analytical;

/// <summary>G/G/1 waiting-time approximation using the course formula.</summary>
public static class GG1Calculator
{
    /// <summary>
    /// Course formula: Lq = rho²(1+Cs²)(Ca²+rho²Cs²) / [2(1-rho)(1+rho²Cs²)].
    /// Wq = Lq/lambda; W = Wq + E[S]; L = lambda W. P0 = 1-rho.
    /// </summary>
    /// <param name="lambda">Arrival rate = 1/E[interarrival].</param>
    /// <param name="meanService">E[S] = 1/mu.</param>
    /// <param name="ca2">Squared coefficient of variation of inter-arrival times.</param>
    /// <param name="cs2">Squared coefficient of variation of service times.</param>
    public static AnalyticalResult Compute(double lambda, double meanService, double ca2, double cs2)
    {
        Validation.Positive(lambda, nameof(lambda));
        Validation.Positive(meanService, nameof(meanService));
        Validation.NonNegative(ca2, nameof(ca2));
        Validation.NonNegative(cs2, nameof(cs2));

        double mu = 1 / meanService;
        double rho = lambda * meanService;
        var workings = new List<string>
        {
            "G/G/1 results use the course approximation formula, not an exact closed-form solution.",
            $"ρ = λ·E[S] = {N(lambda)}·{N(meanService)} = {N(rho)};   Ca² = {N(ca2)},  Cs² = {N(cs2)}"
        };

        if (rho >= 1)
        {
            workings.Add("ρ ≥ 1  →  no steady state; the G/G/1 formula does not apply.");
            return new AnalyticalResult
            {
                Model = ModelKind.GG1, Lambda = lambda, Mu = mu, Servers = 1, Rho = rho,
                IsStable = false, IsExact = false, Method = "Approximation (course G/G/1 formula)",
                Message = $"Unstable: ρ = {N(rho)} ≥ 1. No steady-state values exist (the trace/simulation is still shown).",
                Ca2 = ca2, Cs2 = cs2, Workings = workings
            };
        }

        double rho2 = rho * rho;
        double numerator = rho2 * (1 + cs2) * (ca2 + rho2 * cs2);
        double denominator = 2 * (1 - rho) * (1 + rho2 * cs2);
        double lq = numerator / denominator;
        double wq = lq / lambda;
        double w = wq + meanService;
        double l = lambda * w;

        workings.Add($"Lq ≈ ρ²(1+Cs²)(Ca²+ρ²Cs²) / [2(1−ρ)(1+ρ²Cs²)] = {N(rho2)}·(1+{N(cs2)})·({N(ca2)}+{N(rho2)}·{N(cs2)}) / [2·{N(1-rho)}·(1+{N(rho2)}·{N(cs2)})] = {N(lq)}");
        workings.Add($"Wq = Lq/λ = {N(lq)}/{N(lambda)} = {N(wq)}");
        workings.Add($"W  = Wq + E[S] = {N(wq)} + {N(meanService)} = {N(w)}");
        workings.Add($"Lq = λ·Wq = {N(lambda)}·{N(wq)} = {N(lq)}");
        workings.Add($"L  = λ·W = {N(lambda)}·{N(w)} = {N(l)}");
        workings.Add($"P0 = 1 − ρ = {N(1 - rho)}   (exact: fraction of time the single server is idle)");

        return new AnalyticalResult
        {
            Model = ModelKind.GG1, Lambda = lambda, Mu = mu, Servers = 1, Rho = rho,
            IsStable = true, IsExact = false, Method = "Approximation (course G/G/1 formula)",
            P0 = 1 - rho, L = l, Lq = lq, W = w, Wq = wq,
            Ca2 = ca2, Cs2 = cs2, Workings = workings
        };
    }

    /// <summary>
    /// Traditional Allen-Cunneen waiting-time estimate for G/G/c.
    /// The dashboard's G/G/1 result uses the course formula above; this helper is available for calculations.
    /// Returns null when unstable.
    /// </summary>
    public static double? AllenCunneenWq(double lambda, double meanService, double ca2, double cs2, int c)
    {
        var mmc = MMcCalculator.Compute(lambda, 1 / meanService, c);
        return mmc.IsStable ? (ca2 + cs2) / 2 * mmc.Wq : null;
    }
}
