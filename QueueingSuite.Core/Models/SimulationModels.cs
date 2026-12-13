
using QueueingSuite.Core.Simulation;

namespace QueueingSuite.Core.Models;

/// <summary>
/// Stores all configuration settings required to execute one queueing simulation.
/// The simulation engine reads this object to determine the queueing model,
/// arrival and service distributions, number of customers, and scheduling discipline.
/// </summary>
public sealed record SimulationConfig
{
    /// <summary>
    /// Determines how waiting customers are selected for service.
    /// FCFS processes customers in arrival order.
    /// Priority processes higher-priority customers before lower-priority customers.
    /// </summary>
    public QueueDiscipline Discipline { get; init; } = QueueDiscipline.FCFS;

    /// <summary>
    /// Specifies the queueing model being simulated:
    /// Selected Kendall queueing model.
    /// </summary>
    public ModelKind Model { get; init; } = ModelKind.MM1;

    /// <summary>
    /// Number of parallel servers in the system.
    /// Multi-server models use multiple parallel servers.
    /// </summary>
    public int Servers { get; init; } = 1;

    /// <summary>
    /// Probability distribution used to generate customer inter-arrival times.
    /// An inter-arrival time is the time between two consecutive customer arrivals.
    /// </summary>
    public required IDistribution Arrival { get; init; }

    /// <summary>
    /// Probability distribution used to generate customer service times.
    /// </summary>
    public required IDistribution Service { get; init; }

    /// <summary>
    /// Total number of customers generated during the simulation.
    /// Zero selects an automatic count from the arrival-rate Poisson cutoff.
    /// </summary>
    public int Customers { get; init; }

    /// <summary>
    /// Number of initial customers excluded from statistical calculations.
    /// These customers are still simulated to allow the system to reach steady state.
    /// </summary>
    public int Warmup { get; init; } = 0;

    /// <summary>
    /// Random seed used to generate reproducible simulation results.
    /// If null, a random seed is selected automatically.
    /// The selected seed is stored in the simulation result.
    /// </summary>
    public int? Seed { get; init; }

    /// <summary>
    /// Enables event logging for arrivals, service starts, and departures.
    /// These events can be used for queue animations and visualizations.
    /// </summary>
    public bool LogEvents { get; init; } = true;

    /// <summary>
    /// Maximum number of events stored in the event log.
    /// This limit helps prevent excessive memory usage during large simulations.
    /// </summary>
    public int MaxLoggedEvents { get; init; } = 30_000;

    /// <summary>
    /// Determines whether detailed customer records and queue-length data
    /// should be stored in the simulation result.
    /// Trace storage can be disabled for additional replications when
    /// only summary statistics are required.
    /// </summary>
    public bool KeepTrace { get; init; } = true;

    /// <summary>
    /// Optional original customer IDs used when replaying real-world data.
    /// IDs are provided in customer arrival order.
    /// </summary>
    public IReadOnlyList<int>? CustomerIds { get; init; }

    /// <summary>True when recorded customer times are replayed instead of generated.</summary>
    public bool IsTraceReplay { get; init; }
}

/// <summary>
/// Defines the scheduling discipline used by the queueing system.
/// </summary>
public enum QueueDiscipline
{
    // First-Come, First-Served scheduling.
    FCFS = 0,

    // Service already in progress is not interrupted.
    NonPreemptivePriority = 1,

    // Keeps compatibility with the old Priority option.
    Priority = NonPreemptivePriority,

    // Higher-priority arrivals can interrupt current service.
    PreemptivePriority = 2
}

/// <summary>
/// Represents the different types of events that can occur
/// during a discrete-event queueing simulation.
/// </summary>
public enum SimEventType
{
    Arrival,
    StartService,
    Departure,
    Preempt
}

/// <summary>
/// Represents one event recorded during the simulation.
/// Server is -1 when a customer arrives but must wait in the queue.
/// QueueLength and InSystem represent system values after the event occurs.
/// </summary>
public readonly record struct SimEvent(
    double Time,
    SimEventType Type,
    int CustomerId,
    int Server,
    int QueueLength,
    int InSystem);

/// <summary>
/// Stores the complete simulation history of an individual customer.
/// It records arrival, service start, service completion, assigned server,
/// warm-up status, and customer priority.
/// </summary>
// Represents one continuous period of service on a particular server.
public readonly record struct ServiceSegment(
    double Start,
    double End,
    int Server
);

public readonly record struct CustomerRecord(
    int Id,
    double Arrival,
    double Start,
    double End,
    int Server,
    bool IsWarmup,
    int Priority = 2,
    double TotalServiceTime = -1,
    IReadOnlyList<ServiceSegment>? ServiceSegments = null)
{
    // Total waiting time, including interruptions.
    public double Wait => TimeInSystem - Service;

    // Total actual service time across all service segments.
    public double Service =>
        TotalServiceTime >= 0
            ? TotalServiceTime
            : End - Start;

    // Total time spent inside the system.
    public double TimeInSystem => End - Arrival;
}

/// <summary>
/// Contains the complete output of one simulation run or real-world trace replay.
/// Stores customer records, performance measurements, server utilization,
/// queue statistics, state probabilities, and recorded simulation events.
/// </summary>
public sealed class SimulationResult
{
    /// <summary>Queueing model used for this simulation.</summary>
    public required ModelKind Model { get; init; }

    /// <summary>Scheduling discipline used: FCFS or Priority.</summary>
    public required QueueDiscipline Discipline { get; init; }

    /// <summary>Number of servers used in the simulation.</summary>
    public required int Servers { get; init; }

    /// <summary>Actual random seed used, allowing the run to be reproduced.</summary>
    public required int SeedUsed { get; init; }

    /// <summary>Total number of customers generated.</summary>
    public required int TotalCustomers { get; init; }

    /// <summary>Number of initial warm-up customers excluded from statistics.</summary>
    public required int Warmup { get; init; }

    /// <summary>Detailed arrival, service, and departure records for customers.</summary>
    public required CustomerRecord[] Customers { get; init; }

    /// <summary>Number of customers included in the statistical calculations.</summary>
    public required int CustomersServed { get; init; }

    /// <summary>Beginning of the observation window.</summary>
    public required double StartTime { get; init; }

    /// <summary>End of the observation window.</summary>
    public required double EndTime { get; init; }

    /// <summary>Total duration of the observation window.</summary>
    public double ObservedTime => EndTime - StartTime;

    /// <summary>
    /// L: Time-average number of customers in the entire system.
    /// Includes both waiting and currently served customers.
    /// </summary>
    public required double L { get; init; }

    /// <summary>Lq: Time-average number of customers waiting in the queue.</summary>
    public required double Lq { get; init; }

    /// <summary>W: Average total time a customer spends in the system.</summary>
    public required double W { get; init; }

    /// <summary>Wq: Average time a customer spends waiting before service.</summary>
    public required double Wq { get; init; }

    /// <summary>
    /// Overall server utilization:
    /// total busy time divided by the total available server time.
    /// </summary>
    public required double Utilization { get; init; }

    /// <summary>Individual utilization values for each server.</summary>
    public required double[] ServerUtilization { get; init; }

    /// <summary>Maximum number of customers waiting in the queue at one time.</summary>
    public required int MaxQueue { get; init; }

    /// <summary>Fraction of customers who had to wait before receiving service.</summary>
    public required double PWait { get; init; }

    /// <summary>Fraction of observation time during which the system was empty.</summary>
    public required double P0 { get; init; }

    /// <summary>
    /// Total time spent in each system state.
    /// Index n represents the time during which exactly n customers were in the system.
    /// </summary>
    public required double[] StateTime { get; init; }

    /// <summary>
    /// Number of customers already in the system when each new customer arrives.
    /// Used for checking arrival-related statistical properties such as PASTA.
    /// </summary>
    public required int[] SeenByArrival { get; init; }

    /// <summary>
    /// Time points at which the queue length changes.
    /// </summary>
    public required double[] QueueTimes { get; init; }

    /// <summary>
    /// Queue length corresponding to each entry in QueueTimes.
    /// QueueValues[i] applies from QueueTimes[i] until the next change.
    /// </summary>
    public required int[] QueueValues { get; init; }

    /// <summary>Chronological list of recorded simulation events.</summary>
    public required IReadOnlyList<SimEvent> Events { get; init; }

    /// <summary>Indicates whether the event log exceeded its configured size limit.</summary>
    public required bool EventsTruncated { get; init; }

    /// <summary>
    /// Calculates the estimated probability of finding n customers in the system.
    /// Each state's total time is divided by the complete observation time.
    /// </summary>
    public double[] StateProbabilities
    {
        get
        {
            double total = StateTime.Sum();

            return total > 0
                ? StateTime.Select(t => t / total).ToArray()
                : new double[StateTime.Length];
        }
    }

    /// <summary>
    /// Returns customer records excluding the initial warm-up customers.
    /// These are the records used for normal performance statistics.
    /// </summary>
    public IEnumerable<CustomerRecord> Counted =>
        Customers.Where(c => !c.IsWarmup);

    /// <summary>
    /// Calculates the cumulative average waiting time.
    /// Each element represents the average wait from the first counted
    /// customer up to that customer's position in the simulation.
    /// </summary>
    public double[] CumulativeAverageWait()
    {
        var counted = Customers
            .Where(c => !c.IsWarmup)
            .ToArray();

        var result = new double[counted.Length];
        double sum = 0;

        for (int i = 0; i < counted.Length; i++)
        {
            sum += counted[i].Wait;
            result[i] = sum / (i + 1);
        }

        return result;
    }

    /// <summary>
    /// Calculates cumulative average waiting time at selected customer indices.
    /// Sampling reduces the number of points needed for charts when simulations
    /// contain a very large number of customers.
    /// </summary>
    /// <param name="maxPoints">Approximate maximum number of chart points.</param>
    public (int Index, double Average)[] CumulativeAverageWaitSampled(
        int maxPoints = 3000)
    {
        int n = TotalCustomers - Warmup;

        if (n <= 0 || Customers.Length == 0)
            return Array.Empty<(int, double)>();

        int stride = Math.Max(1, n / maxPoints);

        var points = new List<(int, double)>(maxPoints + 2);
        double sum = 0;

        for (int i = 0; i < n; i++)
        {
            sum += Customers[Warmup + i].Wait;

            // Store a point after each sampling interval and always include the last customer.
            if ((i + 1) % stride == 0 || i == n - 1)
                points.Add((i + 1, sum / (i + 1)));
        }

        return points.ToArray();
    }

    /// <summary>
    /// Creates a histogram of customer waiting times.
    /// The histogram uses equal-width bins and limits the displayed range
    /// to approximately the 99.5th percentile to reduce the effect of extreme outliers.
    /// </summary>
    /// <param name="bins">Number of histogram intervals.</param>
    public WaitHistogram BuildWaitHistogram(int bins = 30)
    {
        double max = 0;
        int total = 0;
        int zero = 0;

        // Find the maximum waiting time and count customers who did not wait.
        for (int i = Warmup; i < Customers.Length; i++)
        {
            double w = Customers[i].Wait;

            if (w > max)
                max = w;

            if (w <= 1e-12)
                zero++;

            total++;
        }

        // Handle empty datasets or cases where every customer starts immediately.
        if (total == 0 || max <= 1e-12)
        {
            return new WaitHistogram(
                new int[bins],
                0,
                total == 0 ? 0 : 1.0,
                total);
        }

        // Build a fine-grained histogram to estimate the 99.5th percentile
        // without sorting the complete customer dataset.
        const int fine = 4000;

        var pre = new int[fine];
        double fineWidth = max / fine;

        for (int i = Warmup; i < Customers.Length; i++)
        {
            int index = Math.Min(
                fine - 1,
                (int)(Customers[i].Wait / fineWidth));

            pre[index]++;
        }

        // Locate the approximate percentile cutoff using cumulative frequencies.
        long target = (long)Math.Ceiling(total * 0.995);
        long cum = 0;
        int cutBin = fine - 1;

        for (int b = 0; b < fine; b++)
        {
            cum += pre[b];

            if (cum >= target)
            {
                cutBin = b;
                break;
            }
        }

        double cut = (cutBin + 1) * fineWidth;

        // Build the final histogram using the calculated cutoff.
        var counts = new int[bins];
        double width = cut / bins;

        for (int i = Warmup; i < Customers.Length; i++)
        {
            double w = Customers[i].Wait;

            // Values above the cutoff are excluded from the displayed bars.
            if (w > cut)
                continue;

            int index = Math.Min(
                bins - 1,
                (int)(w / width));

            counts[index]++;
        }

        return new WaitHistogram(
            counts,
            cut,
            zero / (double)total,
            total);
    }

    /// <summary>
    /// Calculates the actual inter-arrival times observed during the simulation.
    /// The first customer's arrival time is measured from time zero.
    /// </summary>
    public double[] InterArrivalTimes()
    {
        var result = new double[Customers.Length];
        double previous = 0;

        for (int i = 0; i < result.Length; i++)
        {
            result[i] = Customers[i].Arrival - previous;
            previous = Customers[i].Arrival;
        }

        return result;
    }

    /// <summary>
    /// Returns the actual service duration recorded for every customer.
    /// </summary>
    public double[] ServiceTimes() =>
        Customers.Select(c => c.Service).ToArray();
}

/// <summary>
/// Stores the frequency distribution of customer waiting times.
/// Counts[i] represents the number of customers in histogram bin i.
/// </summary>
public sealed record WaitHistogram(
    int[] Counts,
    double Cut,
    double ZeroShare,
    int Total)
{
    /// <summary>Calculates the width of each histogram interval.</summary>
    public double BinWidth =>
        Counts.Length > 0 ? Cut / Counts.Length : 0;
}
