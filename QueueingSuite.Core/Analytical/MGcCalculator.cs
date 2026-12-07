using QueueingSuite.Core.Models;
using static QueueingSuite.Core.Models.Fmt;

namespace QueueingSuite.Core.Analytical;

/// <summary>Allen-Cunneen approximations for M/G/c and G/G/c queues.</summary>
public static class MGcCalculator
{
    public static AnalyticalResult Compute(double lambda, double meanService, double cs2, int c) =>
        ComputeCore(ModelKind.MGc, lambda, meanService, 1, cs2, c);

    public static AnalyticalResult ComputeGG(double lambda, double meanService, double ca2, double cs2, int c) =>
        ComputeCore(ModelKind.GGc, lambda, meanService, ca2, cs2, c);

    private static AnalyticalResult ComputeCore(ModelKind model, double lambda, double meanService, double ca2, double cs2, int c)
    {
        Validation.Positive(lambda, nameof(lambda));
        Validation.Positive(meanService, nameof(meanService));
        Validation.NonNegative(ca2, nameof(ca2));
        Validation.NonNegative(cs2, nameof(cs2));
        if (c < 1 || c > MMcCalculator.MaxServers)
            throw new ArgumentException($"Number of servers c must be an integer between 1 and {MMcCalculator.MaxServers} (got {c}).", nameof(c));

        double mu = 1 / meanService;
        double rho = lambda * meanService / c;
        string method = model == ModelKind.MGc ? "Approximation (Allen-Cunneen M/G/c)" : "Approximation (Allen-Cunneen G/G/c)";
        var workings = new List<string>
        {
            $"{model.Label()} uses the Allen-Cunneen approximation; results are not exact.",
            $"ρ = λ·E[S]/c = {N(lambda)}·{N(meanService)}/{c} = {N(rho)}; Ca² = {N(ca2)}, Cs² = {N(cs2)}"
        };

        if (rho >= 1)
        {
            workings.Add("ρ ≥ 1 → offered load meets or exceeds total capacity; no steady state exists.");
            return new AnalyticalResult
            {
                Model = model, Lambda = lambda, Mu = mu, Servers = c, Rho = rho,
                IsStable = false, IsExact = false, Method = method,
                Message = $"Unstable: ρ = {N(rho)} ≥ 1. No steady-state values exist.",
                Ca2 = ca2, Cs2 = cs2, Workings = workings
            };
        }

        // Allen-Cunneen: Wq(G/G/c) ≈ ((Ca² + Cs²)/2) Wq(M/M/c).
        var mmc = MMcCalculator.Compute(lambda, mu, c);
        double factor = (ca2 + cs2) / 2;
        double wq = factor * mmc.Wq!.Value;
        double w = wq + meanService;
        double lq = lambda * wq;
        double l = lambda * w;
        double offeredLoad = lambda / mu;
        workings.Add($"Wq ≈ ((Ca²+Cs²)/2)·Wq(M/M/c) = (({N(ca2)}+{N(cs2)})/2)·{N(mmc.Wq.Value)} = {N(wq)}");
        workings.Add($"W = Wq + E[S] = {N(wq)} + {N(meanService)} = {N(w)}");
        workings.Add($"Lq = λ·Wq = {N(lambda)}·{N(wq)} = {N(lq)};  L = λ·W = {N(lambda)}·{N(w)} = {N(l)}");
        workings.Add($"For M/G/c, Ca² = 1 (Poisson arrivals). P0 and P(wait) use the M/M/c Erlang-C terms as in the supplied formula.");
        workings.Add($"a = λ/μ = {N(lambda)}/{N(mu)} = {N(offeredLoad)};  P0 = {N(mmc.P0!.Value)}");
        workings.Add($"P(wait) ≈ P0·a^c/[c!(1−ρ)] = {N(mmc.P0.Value)}·{N(offeredLoad)}^{c}/[{c}!(1−{N(rho)})] = {N(mmc.PWait!.Value)}");
        return new AnalyticalResult
        {
            Model = model, Lambda = lambda, Mu = mu, Servers = c, Rho = rho,
            IsStable = true, IsExact = false, Method = method,
            P0 = mmc.P0, PWait = mmc.PWait,
            L = l, Lq = lq, W = w, Wq = wq, Ca2 = ca2, Cs2 = cs2,
            Workings = workings
        };
    }
}
