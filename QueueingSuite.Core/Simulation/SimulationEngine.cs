
using QueueingSuite.Core.Models;

namespace QueueingSuite.Core.Simulation;

/// <summary>
/// Discrete-event simulation engine for queueing systems.
///
/// The engine processes two types of events:
/// 1. Arrival: A new customer enters the system.
/// 2. Departure: A customer finishes service and leaves.
///
/// FCFS serves waiting customers in arrival order.
/// Priority serves customers according to priority level:
/// 3 = High, 2 = Medium, 1 = Low.
///
/// Priority scheduling is non-preemptive. A customer already receiving
/// service is not interrupted when a higher-priority customer arrives.
/// </summary>
public static class SimulationEngine
{
    // Departure events are processed before arrivals when both occur
    // at exactly the same time.
    private enum Kind
    {
        Departure = 0,
        Arrival = 1
    }

    // Represents one event in the future-event list.
    private readonly record struct FutureEvent(
        double Time,
        Kind Type,
        int Customer,
        int Server
    );

    /// <summary>
    /// Executes one complete simulation run.
    /// Progress is reported between 0 and 1.
    /// Cancellation is supported through the cancellation token.
    /// </summary>
    public static SimulationResult Run(
        SimulationConfig cfg,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        Validate(cfg);

        int n = cfg.Customers;
        int c = cfg.Servers;
        int warmup = cfg.Warmup;

        // Generate a seed when the user has not supplied one.
        int seed = cfg.Seed ?? Random.Shared.Next(1, int.MaxValue);

        // Separate random streams make the simulation reproducible.
        var arrivalRng = new Random(Seeds.Mix(seed, 1));
        var serviceRng = new Random(Seeds.Mix(seed, 2));
        var priorityRng = new Random(Seeds.Mix(seed, 3));

        // Assign each customer a priority independently of arrival
        // and service times. This makes comparisons between disciplines
        // fair when the same seed is used.
        var priorities = Enumerable.Range(0, n)
            .Select(_ => priorityRng.Next(1, 4))
            .ToArray();

        cfg.Arrival.Reset();
        cfg.Service.Reset();

        // Future-event list, ordered by event time and event sequence.
        var fel = new PriorityQueue<FutureEvent, (double, int, long)>();
        long eventSequence = 0;

        void Schedule(FutureEvent e)
        {
            fel.Enqueue(
                e,
                (e.Time, (int)e.Type, eventSequence++)
            );
        }

        // Arrays store the important timestamps for every customer.
        var arrivalT = new double[n];
        var startT = new double[n];
        var endT = new double[n];
        var serverOf = new int[n];
        var seen = new int[n];

        // Waiting customers are ordered by:
        // 1. Priority (higher priority first).
        // 2. Arrival sequence (earlier arrival first).
        //
        // Negative priority is used because PriorityQueue sorts
        // priorities in ascending order.
        var waiting = new PriorityQueue<int, (int PriorityKey, long ArrivalSequence)>();

        long arrivalSequence = 0;

        // True means that the corresponding server is currently busy.
        var busy = new bool[c];

        int inSystem = 0;
        int inQueue = 0;
        int generated = 0;
        int departed = 0;
        int maxQueue = 0;

        // Time-weighted statistics.
        bool measuring = false;
        double t0 = 0;
        double lastT = 0;
        double areaN = 0;
        double areaNq = 0;

        // StateTime[i] stores the total time spent with i customers
        // inside the system.
        var stateTime = new List<double> { 0 };

        // Event log used by the UI animation and Gantt chart.
        var events = new List<SimEvent>();
        bool truncated = false;

        void Log(double t, SimEventType type, int cust, int server)
        {
            if (!cfg.LogEvents)
                return;

            // Avoid excessive memory usage for very large simulations.
            if (events.Count >= cfg.MaxLoggedEvents)
            {
                truncated = true;
                return;
            }

            events.Add(new SimEvent(
                t,
                type,
                cfg.CustomerIds?[cust] ?? cust + 1,
                server,
                inQueue,
                inSystem
            ));
        }

        // Queue length history used for the queue-length chart.
        var qTimes = new List<double> { 0 };
        var qVals = new List<int> { 0 };

        void MarkQueue(double t)
        {
            if (qVals[^1] == inQueue && qTimes[^1] != t)
                return;

            // If multiple changes happen at the same time,
            // keep only the final queue length for that instant.
            if (qTimes[^1] == t)
            {
                qVals[^1] = inQueue;
            }
            else
            {
                qTimes.Add(t);
                qVals.Add(inQueue);
            }
        }

        // Accumulate the area under the N(t) and Nq(t) curves.
        // This allows calculation of time-weighted L and Lq.
        void Advance(double t)
        {
            if (measuring)
            {
                double dt = t - lastT;

                if (dt > 0)
                {
                    areaN += inSystem * dt;
                    areaNq += inQueue * dt;

                    while (stateTime.Count <= inSystem)
                        stateTime.Add(0);

                    stateTime[inSystem] += dt;
                }
            }

            lastT = t;
        }

        /// <summary>
        /// Starts service for a customer on a selected server.
        /// </summary>
        void StartService(int cust, int server, double t)
        {
            busy[server] = true;

            double serviceTime = cfg.Service.Sample(serviceRng);

            if (!double.IsFinite(serviceTime) || serviceTime < 0)
            {
                throw new InvalidOperationException(
                    $"Service distribution produced an invalid time ({serviceTime})."
                );
            }

            startT[cust] = t;
            endT[cust] = t + serviceTime;
            serverOf[cust] = server;

            // Schedule the customer's departure.
            Schedule(new FutureEvent(
                t + serviceTime,
                Kind.Departure,
                cust,
                server
            ));

            Log(t, SimEventType.StartService, cust, server);
        }

        // Schedule the first customer's arrival.
        double firstGap = cfg.Arrival.Sample(arrivalRng);
        CheckGap(firstGap);

        Schedule(new FutureEvent(
            firstGap,
            Kind.Arrival,
            0,
            -1
        ));

        generated = 1;

        double endTime = 0;
        int steps = 0;

        // Main discrete-event simulation loop.
        while (fel.Count > 0)
        {
            var e = fel.Dequeue();

            // Periodically report progress and check cancellation.
            if ((++steps & 4095) == 0)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(
                    Math.Min(1.0, departed / (double)n)
                );
            }

            Advance(e.Time);
            endTime = e.Time;

            // -------------------------------------------------
            // ARRIVAL EVENT
            // -------------------------------------------------
            if (e.Type == Kind.Arrival)
            {
                int i = e.Customer;

                arrivalT[i] = e.Time;

                // Start collecting statistics when the first
                // non-warmup customer arrives.
                if (i == warmup)
                {
                    measuring = true;
                    t0 = e.Time;
                    lastT = e.Time;
                }

                // Record the number of customers present before
                // this customer enters the system.
                seen[i] = inSystem;

                inSystem++;

                // Check whether a server is available.
                int freeServer = Array.IndexOf(busy, false);

                if (freeServer >= 0)
                {
                    // Customer enters service immediately.
                    Log(e.Time, SimEventType.Arrival, i, freeServer);
                    StartService(i, freeServer, e.Time);
                }
                else
                {
                    // No server is available, so the customer joins
                    // the waiting queue.
                    int priorityKey =
                        cfg.Discipline == QueueDiscipline.Priority
                            ? -priorities[i]
                            : 0;

                    waiting.Enqueue(
                        i,
                        (priorityKey, arrivalSequence++)
                    );

                    inQueue++;

                    if (measuring)
                        maxQueue = Math.Max(maxQueue, inQueue);

                    Log(e.Time, SimEventType.Arrival, i, -1);
                }

                MarkQueue(e.Time);

                // Generate the next customer's arrival.
                if (generated < n)
                {
                    double gap = cfg.Arrival.Sample(arrivalRng);
                    CheckGap(gap);

                    Schedule(new FutureEvent(
                        e.Time + gap,
                        Kind.Arrival,
                        generated,
                        -1
                    ));

                    generated++;
                }
            }

            // -------------------------------------------------
            // DEPARTURE EVENT
            // -------------------------------------------------
            else
            {
                departed++;
                inSystem--;

                // The server becomes available.
                busy[e.Server] = false;

                Log(
                    e.Time,
                    SimEventType.Departure,
                    e.Customer,
                    e.Server
                );

                // If customers are waiting, select the next one
                // according to the configured queue discipline.
                if (waiting.Count > 0)
                {
                    int nextCustomer = waiting.Dequeue();

                    inQueue--;

                    // The released server immediately starts
                    // serving the selected customer.
                    StartService(
                        nextCustomer,
                        e.Server,
                        e.Time
                    );
                }

                MarkQueue(e.Time);
            }
        }

        progress?.Report(1.0);

        // -----------------------------------------------------
        // CALCULATE SIMULATION RESULTS
        // -----------------------------------------------------

        var records = cfg.KeepTrace
            ? new CustomerRecord[n]
            : Array.Empty<CustomerRecord>();

        // Create one record for every customer when tracing is enabled.
        for (int i = 0; cfg.KeepTrace && i < n; i++)
        {
            records[i] = new CustomerRecord(
                cfg.CustomerIds?[i] ?? i + 1,
                arrivalT[i],
                startT[i],
                endT[i],
                serverOf[i],
                i < warmup,
                priorities[i]
            );
        }

        double observed = endTime - t0;

        var busyTime = new double[c];

        double sumWait = 0;
        double sumSys = 0;

        int waited = 0;
        int counted = 0;

        // Calculate customer-based statistics.
        // Warm-up customers are excluded.
        for (int i = warmup; i < n; i++)
        {
            double wait = startT[i] - arrivalT[i];

            sumWait += wait;
            sumSys += endT[i] - arrivalT[i];

            if (wait > 1e-12)
                waited++;

            counted++;
        }

        // Calculate the busy time of each server.
        // Service intervals are clipped to the observation window.
        for (int i = 0; i < n; i++)
        {
            double from = Math.Max(startT[i], t0);

            if (endT[i] > from)
            {
                busyTime[serverOf[i]] += endT[i] - from;
            }
        }

        var serverUtil = busyTime
            .Select(b => observed > 0 ? Math.Min(1, b / observed) : 0)
            .ToArray();

        double util = serverUtil.Length > 0
            ? serverUtil.Average()
            : 0;

        double sumState = stateTime.Sum();

        // Return all statistics and event information.
        return new SimulationResult
        {
            Model = cfg.Model,
            Discipline = cfg.Discipline,
            Servers = c,
            SeedUsed = seed,
            TotalCustomers = n,
            Warmup = warmup,

            Customers = records,
            CustomersServed = counted,

            StartTime = t0,
            EndTime = endTime,

            L = observed > 0 ? areaN / observed : 0,
            Lq = observed > 0 ? areaNq / observed : 0,

            W = counted > 0 ? sumSys / counted : 0,
            Wq = counted > 0 ? sumWait / counted : 0,

            Utilization = util,
            ServerUtilization = serverUtil,

            MaxQueue = maxQueue,

            PWait = counted > 0
                ? waited / (double)counted
                : 0,

            P0 = sumState > 0
                ? stateTime[0] / sumState
                : 0,

            StateTime = stateTime.ToArray(),
            SeenByArrival = cfg.KeepTrace
                ? seen
                : Array.Empty<int>(),

            QueueTimes = cfg.KeepTrace
                ? qTimes.ToArray()
                : Array.Empty<double>(),

            QueueValues = cfg.KeepTrace
                ? qVals.ToArray()
                : Array.Empty<int>(),

            Events = events,
            EventsTruncated = truncated
        };
    }

    /// <summary>
    /// Validates an inter-arrival time generated by the arrival distribution.
    /// </summary>
    private static void CheckGap(double gap)
    {
        if (!double.IsFinite(gap) || gap < 0)
        {
            throw new InvalidOperationException(
                $"Arrival distribution produced an invalid inter-arrival time ({gap})."
            );
        }
    }

    /// <summary>
    /// Checks whether the simulation configuration contains valid values.
    /// </summary>
    private static void Validate(SimulationConfig cfg)
    {
        if (cfg.Servers < 1 || cfg.Servers > 50)
            throw new ArgumentException("Servers must be between 1 and 50.");

        if (cfg.Customers < 1)
            throw new ArgumentException("Number of customers must be at least 1.");

        if (cfg.Warmup < 0 || cfg.Warmup >= cfg.Customers)
        {
            throw new ArgumentException(
                "Warm-up must be >= 0 and smaller than the number of customers."
            );
        }

        if (cfg.CustomerIds is not null &&
            cfg.CustomerIds.Count < cfg.Customers)
        {
            throw new ArgumentException(
                "CustomerIds must have one entry per customer."
            );
        }

        if (cfg.MaxLoggedEvents < 0)
            throw new ArgumentException("MaxLoggedEvents cannot be negative.");
    }
}

/// <summary>
/// Helper methods for creating independent random seeds.
/// This allows separate arrival, service, and priority streams.
/// </summary>
public static class Seeds
{
    /// <summary>
    /// Creates a reproducible seed for a particular random stream.
    /// </summary>
    public static int Mix(int seed, int stream)
    {
        unchecked
        {
            ulong z = (ulong)(uint)seed
                + 0x9E3779B97F4A7C15UL * (ulong)(stream + 1);

            z = (z ^ (z >> 30))
                * 0xBF58476D1CE4E5B9UL;

            z = (z ^ (z >> 27))
                * 0x94D049BB133111EBUL;

            z ^= z >> 31;

            return (int)(z & 0x7FFFFFFF);
        }
    }
}
