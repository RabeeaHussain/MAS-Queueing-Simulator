
using QueueingSuite.Core.Data;
using QueueingSuite.Core.Simulation;

namespace QueueingSuite.Core.Models;

/// <summary>
/// Determines whether the application displays analytical results,
/// simulation results, or compares both.
/// </summary>
public enum RunMode
{
    Analytical,
    Simulation,
    Compare
}

/// <summary>
/// Stores all parameters entered by the user in the application sidebar.
/// This class only holds input values. The QueueRunner and InputValidator
/// handle calculations, model selection, and input validation.
/// </summary>
public sealed record QueueInputs
{
    /// <summary>
    /// Queue scheduling discipline.
    /// FCFS serves customers in arrival order.
    /// Priority serves higher-priority customers first.
    /// Priority scheduling is non-preemptive.
    /// </summary>
    public QueueDiscipline Discipline { get; init; } = QueueDiscipline.FCFS;

    /// <summary>
    /// Selected queueing model.
    /// </summary>
    public ModelKind Model { get; init; } = ModelKind.MM1;

    /// <summary>
    /// Arrival rate (lambda): average number of customer arrivals per time unit.
    /// Mean inter-arrival time = 1 / lambda.
    /// </summary>
    public double Lambda { get; init; } = 4;

    /// <summary>
    /// Service rate (mu): average number of customers served per time unit.
    /// Mean service time = 1 / mu.
    /// </summary>
    public double Mu { get; init; } = 6;

    /// <summary>
    /// Number of parallel servers.
    /// This value is used by multi-server models.
    /// All other supported models use one server.
    /// </summary>
    public int Servers { get; init; } = 2;

    /// <summary>
    /// G/G/1 arrival-time distribution.
    /// </summary>
    public DistributionKind ArrivalKind { get; init; } = DistributionKind.Exponential;

    /// <summary>
    /// Coefficient of variation (CV) for inter-arrival times.
    /// </summary>
    public double ArrivalCv { get; init; } = 1;

    /// <summary>
    /// Service-time distribution used by M/G/1 and G/G/1.
    /// </summary>
    public DistributionKind ServiceKind { get; init; } = DistributionKind.Exponential;

    /// <summary>
    /// Coefficient of variation (CV) for service times.
    /// </summary>
    public double ServiceCv { get; init; } = 1;

    /// <summary>
    /// Total number of customers to generate during the simulation.
    /// Zero selects an automatic count from the resolved arrival-rate Poisson cutoff.
    /// </summary>
    public int Customers { get; init; }

    /// <summary>
    /// Number of initial customers excluded from statistics.
    /// These customers are simulated to allow the system to reach a more
    /// representative operating state.
    /// </summary>
    public int Warmup { get; init; } = 0;

    /// <summary>
    /// Random seed used to reproduce a simulation.
    /// Null means that a random seed will be generated.
    /// </summary>
    public int? Seed { get; init; }

    /// <summary>
    /// Number of independent simulation runs used for replication analysis.
    /// </summary>
    public int Replications { get; init; } = 1;

    /// <summary>
    /// Optional fitted session data.
    /// When provided, the application uses observed KFC arrival and service data
    /// instead of generating new random customer data.
    /// </summary>
    public SessionFit? Session { get; init; }

    /// <summary>
    /// Observed inter-arrival times used when the Empirical arrival
    /// distribution is selected.
    /// </summary>
    public IReadOnlyList<double>? EmpiricalInterArrivals { get; init; }

    /// <summary>
    /// Observed service times used when the Empirical service
    /// distribution is selected.
    /// </summary>
    public IReadOnlyList<double>? EmpiricalServices { get; init; }

    /// <summary>
    /// Returns the effective number of servers for the selected model.
    /// Multi-server models use the entered server count.
    /// </summary>
    public int EffectiveServers => Model is ModelKind.MMc or ModelKind.MGc or ModelKind.GGc ? Servers : 1;

    /// <summary>
    /// Indicates whether the simulation is using fitted KFC session data.
    /// </summary>
    public bool UsesKfcData => Session is not null;
}

/// <summary>
/// Contains the resolved distributions and calculated parameters
/// that the analytical formulas and simulation engine will use.
/// </summary>
public sealed class ResolvedModel
{
    /// <summary>
    /// Resolved inter-arrival time distribution.
    /// </summary>
    public required IDistribution Arrival { get; init; }

    /// <summary>
    /// Resolved service-time distribution.
    /// </summary>
    public required IDistribution Service { get; init; }

    /// <summary>
    /// Actual arrival rate calculated from the mean inter-arrival time.
    /// Lambda = 1 / mean inter-arrival time.
    /// </summary>
    public required double Lambda { get; init; }

    /// <summary>
    /// Mean service time.
    /// </summary>
    public required double MeanService { get; init; }

    /// <summary>
    /// Service rate calculated from the mean service time.
    /// Mu = 1 / mean service time.
    /// </summary>
    public double Mu => 1 / MeanService;

    /// <summary>
    /// Variance of the service-time distribution.
    /// </summary>
    public required double VarService { get; init; }

    /// <summary>
    /// Squared coefficient of variation of inter-arrival times.
    /// </summary>
    public required double Ca2 { get; init; }

    /// <summary>
    /// Squared coefficient of variation of service times.
    /// </summary>
    public required double Cs2 { get; init; }

    /// <summary>
    /// Effective number of servers used by the selected model.
    /// </summary>
    public required int Servers { get; init; }

    /// <summary>
    /// Server utilization (rho).
    /// Rho = lambda * mean service time / number of servers.
    /// </summary>
    public double Rho => Lambda * MeanService / Servers;
}

/// <summary>
/// Stores one metric in the analytical-versus-simulation comparison table.
/// </summary>
public sealed record ComparisonRow(
    string Metric,
    double? Analytical,
    double? Simulated,
    double? SimHalfWidth,
    double? PercentError
);

/// <summary>
/// Holds all rows produced when comparing analytical and simulated results.
/// </summary>
public sealed class ComparisonResult
{
    public required IReadOnlyList<ComparisonRow> Rows { get; init; }

    /// <summary>
    /// Finds a comparison row using its metric name.
    /// Returns null if the requested metric does not exist.
    /// </summary>
    public ComparisonRow? Row(string metric) =>
        Rows.FirstOrDefault(r => r.Metric == metric);
}
