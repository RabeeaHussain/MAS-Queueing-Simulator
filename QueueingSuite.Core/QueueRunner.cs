
using QueueingSuite.Core.Analytical;
using QueueingSuite.Core.Data;
using QueueingSuite.Core.Models;
using QueueingSuite.Core.Simulation;

namespace QueueingSuite.Core;

/// <summary>
/// Contains everything produced when the user presses the Run button.
/// </summary>
public sealed class RunOutput
{
    public required QueueInputs Inputs { get; init; }
    public required RunMode Mode { get; init; }
    public required ResolvedModel Resolved { get; init; }

    /// <summary>
    /// Analytical results calculated using queueing theory formulas.
    /// </summary>
    public required AnalyticalResult Analytical { get; init; }

    /// <summary>
    /// Simulation results. Null when only analytical mode is selected.
    /// </summary>
    public ReplicationSummary? Simulation { get; init; }

    /// <summary>
    /// Comparison between analytical and simulated results.
    /// </summary>
    public ComparisonResult? Comparison { get; init; }

    /// <summary>
    /// Warnings generated while validating the input parameters.
    /// </summary>
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Central coordinator for the queueing application.
///
/// This class:
/// 1. Resolves user inputs into distributions and model parameters.
/// 2. Calculates analytical results.
/// 3. Builds simulation configurations.
/// 4. Runs simulations and compares their results.
/// </summary>
public static class QueueRunner
{
    /// <summary>
    /// Converts the user's inputs into the distributions and parameters
    /// required by the analytical calculators and simulation engine.
    /// </summary>
    public static ResolvedModel Resolve(QueueInputs i)
    {
        int c = i.EffectiveServers;

        // When KFC session data is selected, use the fitted observations.
        if (i.Session is { } s)
        {
            if (!s.IsUsable)
            {
                throw new ArgumentException(
                    $"{s.Name} has fewer than 2 customers or zero means, " +
                    "so lambda and mu cannot be fitted."
                );
            }

            double mean = s.MeanService;
            double var = s.Cs2 * mean * mean;

            return new ResolvedModel
            {
                Arrival = new EmpiricalDistribution(s.InterArrivals, "KFC gaps"),
                Service = new EmpiricalDistribution(s.Services, "KFC service"),
                Lambda = s.Lambda,
                MeanService = mean,
                VarService = var,
                Ca2 = s.Ca2,
                Cs2 = s.Cs2,
                Servers = c
            };
        }

        IDistribution arrival;
        IDistribution service;

        // Select distributions according to the chosen queueing model.
        switch (i.Model)
        {
            case ModelKind.MM1:
            case ModelKind.MMc:
                // M/M/1 and M/M/c use exponential arrivals and service.
                arrival = new ExponentialDistribution(i.Lambda);
                service = new ExponentialDistribution(i.Mu);
                break;

            case ModelKind.MGc:
                arrival = new ExponentialDistribution(i.Lambda);
                service = DistributionFactory.Create(i.ServiceKind, 1 / i.Mu, i.ServiceCv, i.EmpiricalServices);
                break;

            case ModelKind.MG1:
                // M/G/1 uses exponential arrivals and a general service distribution.
                arrival = new ExponentialDistribution(i.Lambda);

                service = DistributionFactory.Create(
                    i.ServiceKind,
                    1 / i.Mu,
                    i.ServiceCv,
                    i.EmpiricalServices
                );
                break;

            case ModelKind.GG1:
            case ModelKind.GGc:
                // G/G/1 allows general distributions for both arrivals and service.
                arrival = DistributionFactory.Create(
                    i.ArrivalKind,
                    1 / i.Lambda,
                    i.ArrivalCv,
                    i.EmpiricalInterArrivals
                );

                service = DistributionFactory.Create(
                    i.ServiceKind,
                    1 / i.Mu,
                    i.ServiceCv,
                    i.EmpiricalServices
                );
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(i));
        }

        return new ResolvedModel
        {
            Arrival = arrival,
            Service = service,
            Lambda = 1 / arrival.Mean,
            MeanService = service.Mean,
            VarService = service.Variance,
            Ca2 = arrival.Cv2,
            Cs2 = service.Cv2,
            Servers = c
        };
    }

    /// <summary>
    /// Calculates analytical results using the formula associated
    /// with the selected queueing model.
    /// </summary>
    public static AnalyticalResult Analyze(QueueInputs i) =>
        Analyze(i, Resolve(i));

    /// <summary>
    /// Calculates analytical results using an already resolved model.
    /// </summary>
    public static AnalyticalResult Analyze(QueueInputs i, ResolvedModel r) =>
        i.Model switch
        {
            ModelKind.MM1 =>
                MM1Calculator.Compute(r.Lambda, r.Mu),

            ModelKind.MMc =>
                MMcCalculator.Compute(r.Lambda, r.Mu, r.Servers),

            ModelKind.MG1 =>
                MG1Calculator.Compute(r.Lambda, r.MeanService, r.VarService),

            ModelKind.GG1 =>
                GG1Calculator.Compute(r.Lambda, r.MeanService, r.Ca2, r.Cs2),

            ModelKind.MGc =>
                MGcCalculator.Compute(r.Lambda, r.MeanService, r.Cs2, r.Servers),

            ModelKind.GGc =>
                MGcCalculator.ComputeGG(r.Lambda, r.MeanService, r.Ca2, r.Cs2, r.Servers),

            _ => throw new ArgumentOutOfRangeException(nameof(i))
        };

    /// <summary>
    /// Builds the configuration consumed by the discrete-event simulation engine.
    ///
    /// The selected queue discipline is passed here so that the engine
    /// knows whether to use FCFS or Priority scheduling.
    /// </summary>
    public static SimulationConfig BuildConfig(
        QueueInputs i,
        ResolvedModel r) =>
        new()
        {
            Model = i.Model,

            // Queue configuration
            Servers = r.Servers,
            Discipline = i.Discipline,

            // Arrival and service distributions
            Arrival = r.Arrival,
            Service = r.Service,

            // Simulation settings
            Customers = i.Customers == 0
                ? i.Session?.Count ?? PoissonCountCutoff.CustomerRows(r.Lambda)
                : i.Customers,
            Warmup = i.Warmup,
            Seed = i.Seed
        };

    /// <summary>
    /// Runs the requested mode.
    ///
    /// Analytical mode calculates formulas only.
    /// Simulation mode runs the discrete-event engine.
    /// Compare mode runs both and compares their results.
    /// </summary>
    public static RunOutput Run(
        QueueInputs i,
        RunMode mode,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        // Validate inputs before performing calculations.
        var validation = InputValidator.Validate(i);

        if (!validation.IsValid)
        {
            throw new ArgumentException(
                string.Join(" ", validation.Errors)
            );
        }

        if (i.Customers == 0)
        {
            i = i with { Customers = ResolveAutomaticCustomerCount(i) };
        }

        var resolved = Resolve(i);
        var analytical = Analyze(i, resolved);

        ReplicationSummary? sim = null;
        ComparisonResult? comparison = null;

        if (mode != RunMode.Analytical)
        {
            // KFC data uses recorded observations instead of generated data.
            if (i.Session is { } session)
            {
                var single = TraceReplay.ToSimulationResult(
                    session,
                    resolved.Servers,
                    progress,
                    ct,
                    discipline: i.Discipline
                );

                sim = ReplicationSummary.FromRuns(
                    0,
                    new[] { single }
                );
            }
            else
            {
                // Run the requested number of independent replications.
                sim = ReplicationRunner.Run(
                    BuildConfig(i, resolved),
                    i.Replications,
                    progress,
                    ct
                );
            }

            comparison = Compare(analytical, sim);
        }

        return new RunOutput
        {
            Inputs = i,
            Mode = mode,
            Resolved = resolved,
            Analytical = analytical,
            Simulation = sim,
            Comparison = comparison,
            Warnings = validation.Warnings
        };
    }

// generate the actual customer count when the user leaves it at zero. 
// This is done by calculating the expected number of arrivals during a 
// time period that is long enough to capture the queue's behavior, 
// based on the arrival rate (lambda) and the service rate (mu). 
    internal static int ResolveAutomaticCustomerCount(QueueInputs i)
    {
        if (i.Session is { } session)
            return session.Count;

        return PoissonCountCutoff.CustomerRows(Resolve(i).Lambda);
    }

    /// <summary>
    /// Compares analytical values against simulated averages.
    /// Percentage error = (simulated - analytical) / analytical * 100.
    /// </summary>
    public static ComparisonResult Compare(
        AnalyticalResult a,
        ReplicationSummary s)
    {
        static double? Err(double? formula, double sim) =>
            formula is { } f && Math.Abs(f) > 1e-12
                ? (sim - f) / f * 100
                : null;

        ComparisonRow Row(
            string name,
            double? formula,
            Statistics.ConfidenceInterval ci) =>
            new(
                name,
                formula,
                ci.Mean,
                ci.HasInterval ? ci.HalfWidth : null,
                Err(formula, ci.Mean)
            );

        double? rho = a.IsStable ? a.Rho : null;

        return new ComparisonResult
        {
            Rows = new[]
            {
                Row("Utilization", rho, s.Utilization),
                Row("P0", a.P0, s.P0),
                Row("P(wait)", a.PWait, s.PWait),
                Row("L", a.L, s.L),
                Row("Lq", a.Lq, s.Lq),
                Row("W", a.W, s.W),
                Row("Wq", a.Wq, s.Wq)
            }
        };
    }

    /// <summary>
    /// Generates analytical Lq values for different utilization levels.
    /// These values are used by the Lq versus rho chart.
    /// </summary>
    public static IReadOnlyList<(double Rho, double Lq)> LqVsRho(
        QueueInputs i,
        ResolvedModel r,
        int points = 80,
        double maxRho = 0.97)
    {
        var list = new List<(double, double)>();

        for (int k = 0; k < points; k++)
        {
            double rho = 0.02 + (maxRho - 0.02) * k / (points - 1);

            double lambda = rho * r.Servers / r.MeanService;

            AnalyticalResult res = i.Model switch
            {
                ModelKind.MM1 =>
                    MM1Calculator.Compute(lambda, r.Mu),

                ModelKind.MMc =>
                    MMcCalculator.Compute(lambda, r.Mu, r.Servers),

                ModelKind.MG1 =>
                    MG1Calculator.Compute(lambda, r.MeanService, r.VarService),

                ModelKind.MGc =>
                    MGcCalculator.Compute(lambda, r.MeanService, r.Cs2, r.Servers),

                ModelKind.GG1 =>
                    GG1Calculator.Compute(lambda, r.MeanService, r.Ca2, r.Cs2),

                _ => MGcCalculator.ComputeGG(lambda, r.MeanService, r.Ca2, r.Cs2, r.Servers)
            };

            if (res.Lq is { } lq)
                list.Add((rho, lq));
        }

        return list;
    }
}
