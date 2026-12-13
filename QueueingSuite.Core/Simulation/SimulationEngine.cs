
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using QueueingSuite.Core.Analytical;
using QueueingSuite.Core.Models;

namespace QueueingSuite.Core.Simulation;

/// <summary>
/// Discrete-event simulation engine for queueing systems.
///
/// Supported disciplines:
/// 1. FCFS
/// 2. Non-preemptive Priority
/// 3. Preemptive Priority
///
/// Priority convention:
/// 1 = Highest
/// 2 = Medium
/// 3 = Lowest
///
/// Preemptive priority uses preemptive-resume scheduling.
/// An interrupted customer keeps their remaining service time.
/// </summary>
public static class SimulationEngine
{
    // Departure events are processed before arrivals
    // when both events have exactly the same timestamp.
    private enum Kind
    {
        Departure = 0,
        Arrival = 1
    }

    // Represents an event in the future-event list.
    // Generation identifies valid departure events.
    private readonly record struct FutureEvent(
        double Time,
        Kind Type,
        int Customer,
        int Server,
        int Generation = 0
    );

    /// <summary>
    /// Executes one complete discrete-event simulation.
    /// </summary>
    public static SimulationResult Run(
        SimulationConfig cfg,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        int n = cfg.Customers;
        if (n == 0)
        {
            n = Math.Max(InputValidator.MinimumGeneratedCustomers, PoissonCountCutoff.CustomerRows(1 / cfg.Arrival.Mean));
            if (n > InputValidator.MaxCustomers)
            {
                throw new ArgumentException(
                    $"Number of customers is limited to {InputValidator.MaxCustomers:N0}."
                );
            }
        }

        Validate(cfg, n);

        int c = cfg.Servers;
        int warmup = cfg.Warmup;

        // Generate a seed if the user has not supplied one.
        int seed = cfg.Seed ?? Random.Shared.Next(1, int.MaxValue);

        // Separate random streams make simulation reproducible.
        var arrivalRng = new Random(Seeds.Mix(seed, 1));
        var serviceRng = new Random(Seeds.Mix(seed, 2));
        var priorityRng = new Random(Seeds.Mix(seed, 3));

        // Assign each customer a priority independently.
        // 1 = Highest, 2 = Medium, 3 = Lowest.
        var priorities = Enumerable.Range(0, n)
            .Select(_ => priorityRng.Next(1, 4))
            .ToArray();

        cfg.Arrival.Reset();
        cfg.Service.Reset();

        // Future-event list.
        var fel =
            new PriorityQueue<FutureEvent, (double, int, long)>();

        long eventSequence = 0;

        void Schedule(FutureEvent e)
        {
            fel.Enqueue(
                e,
                (e.Time, (int)e.Type, eventSequence++)
            );
        }

        // Customer timing information.
        var arrivalT = new double[n];
        var startT = Enumerable.Repeat(double.NaN, n).ToArray();
        var endT = new double[n];
        var serverOf = Enumerable.Repeat(-1, n).ToArray();

        // Service requirement and remaining service time.
        // Service is sampled only once per customer.
        var requiredService = Enumerable.Repeat(-1.0, n).ToArray();
        var remainingService = Enumerable.Repeat(-1.0, n).ToArray();

        // Total service actually received by each customer.
        var totalService = new double[n];

        // Time-weighted server busy time.
        var busyTime = new double[c];

        // Current customer on each server.
        var activeCustomer = Enumerable.Repeat(-1, c).ToArray();

        // Time at which each server's current service period began.
        var serviceStartedAt = new double[c];

        // A new generation invalidates an old departure event.
        var serviceGeneration = new int[c];

        // Number of customers already in the system when each
        // customer arrives.
        var seen = new int[n];

        // Waiting queue:
        // Smaller priority value means higher priority.
        // Customer index preserves arrival order for equal priorities.
        //
        // FCFS uses priority key 0 for every customer.
        var waiting =
            new PriorityQueue<int, (int PriorityKey, long ArrivalSequence)>();

        // True means the server is currently busy.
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

        // StateTime[i] stores the time spent with i customers
        // inside the system.
        var stateTime = new List<double> { 0 };

        // Event log for animation and visualisation.
        var events = new List<SimEvent>();
        bool truncated = false;

        void Log(double t, SimEventType type, int cust, int server)
        {
            if (!cfg.LogEvents)
                return;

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

        // Queue length history.
        var qTimes = new List<double> { 0 };
        var qVals = new List<int> { 0 };

        void MarkQueue(double t)
        {
            if (qVals[^1] == inQueue && qTimes[^1] != t)
                return;

            // Keep only the final queue length at the same timestamp.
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

        // Accumulate time-weighted statistics.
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
        /// Closes the current service period of a customer.
        /// This is called at both preemption and departure.
        /// </summary>
        void CloseServiceSegment(int cust, int server, double t)
        {
            double started = serviceStartedAt[server];
            double elapsed = Math.Max(0, t - started);

            totalService[cust] += elapsed;

            // Count only the part of service occurring inside
            // the observation window.
            double observedStart = Math.Max(started, t0);

            if (measuring && t > observedStart)
            {
                busyTime[server] += t - observedStart;
            }
        }

        /// <summary>
        /// Starts or resumes service for a customer.
        /// </summary>
        void StartService(int cust, int server, double t)
        {
            busy[server] = true;
            activeCustomer[server] = cust;
            serviceStartedAt[server] = t;

            // Sample service time only when the customer
            // receives service for the first time.
            if (requiredService[cust] < 0)
            {
                double serviceTime = cfg.Service.Sample(serviceRng);

                if (!double.IsFinite(serviceTime) || serviceTime < 0)
                {
                    throw new InvalidOperationException(
                        $"Service distribution produced an invalid time ({serviceTime})."
                    );
                }

                requiredService[cust] = serviceTime;
                remainingService[cust] = serviceTime;
            }

            // Preserve the first service-start time.
            if (double.IsNaN(startT[cust]))
                startT[cust] = t;

            serverOf[cust] = server;

            // Create a new generation for this service period.
            int generation = ++serviceGeneration[server];

            // Schedule completion using remaining service time.
            Schedule(new FutureEvent(
                t + remainingService[cust],
                Kind.Departure,
                cust,
                server,
                generation
            ));

            Log(t, SimEventType.StartService, cust, server);
        }

        // Schedule the first customer arrival.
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

        // -----------------------------------------------------
        // MAIN DISCRETE-EVENT SIMULATION LOOP
        // -----------------------------------------------------

        while (fel.Count > 0)
        {
            var e = fel.Dequeue();

            // Ignore departure events invalidated by preemption.
            // This check must occur before advancing simulation time.
            if (e.Type == Kind.Departure)
            {
                if (e.Generation != serviceGeneration[e.Server] ||
                    activeCustomer[e.Server] != e.Customer)
                {
                    continue;
                }
            }

            // Periodically check cancellation and report progress.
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

                // Begin observation after the warm-up customers.
                if (i == warmup)
                {
                    measuring = true;
                    t0 = e.Time;
                    lastT = e.Time;
                }

                seen[i] = inSystem;

                inSystem++;

                // Check for an available server.
                int freeServer = Array.IndexOf(busy, false);

                if (freeServer >= 0)
                {
                    Log(e.Time, SimEventType.Arrival, i, freeServer);

                    StartService(i, freeServer, e.Time);
                }
                else
                {
                    bool preemptive =
                        cfg.Discipline == QueueDiscipline.PreemptivePriority;

                    int victimServer = -1;

                    // Find the lowest-priority active customer
                    // who can be interrupted by the new arrival.
                    if (preemptive)
                    {
                        for (int server = 0; server < c; server++)
                        {
                            int active = activeCustomer[server];

                            if (active < 0)
                                continue;

                            // Only a strictly higher-priority arrival
                            // can interrupt active service.
                            if (priorities[i] >= priorities[active])
                                continue;

                            // Select the lowest-priority active customer.
                            if (victimServer < 0 ||
                                priorities[active] >
                                priorities[activeCustomer[victimServer]])
                            {
                                victimServer = server;
                            }
                        }
                    }

                    if (victimServer >= 0)
                    {
                        // Customer currently being interrupted.
                        int interrupted = activeCustomer[victimServer];

                        // Calculate service already received.
                        double elapsed =
                            e.Time - serviceStartedAt[victimServer];

                        // Preserve the remaining service duration.
                        remainingService[interrupted] = Math.Max(
                            0,
                            remainingService[interrupted] - elapsed
                        );

                        // Close the interrupted service period.
                        CloseServiceSegment(
                            interrupted,
                            victimServer,
                            e.Time
                        );

                        // Invalidate the interrupted customer's old
                        // departure event.
                        serviceGeneration[victimServer]++;

                        // Release the server.
                        busy[victimServer] = false;
                        activeCustomer[victimServer] = -1;

                        // The new customer joins the priority queue.
                        waiting.Enqueue(
                            i,
                            (priorities[i], i)
                        );

                        inQueue++;

                        // The interrupted customer also returns
                        // to the waiting queue with remaining service.
                        waiting.Enqueue(
                            interrupted,
                            (priorities[interrupted], interrupted)
                        );

                        inQueue++;

                        Log(e.Time, SimEventType.Arrival, i, -1);

                        Log(
                            e.Time,
                            SimEventType.Preempt,
                            interrupted,
                            victimServer
                        );

                        if (measuring)
                            maxQueue = Math.Max(maxQueue, inQueue);

                        // Select the highest-priority waiting customer.
                        int nextCustomer = waiting.Dequeue();

                        inQueue--;

                        // Start or resume service.
                        StartService(
                            nextCustomer,
                            victimServer,
                            e.Time
                        );
                    }
                    else
                    {
                        // No server can be interrupted.
                        int priorityKey =
                            cfg.Discipline == QueueDiscipline.FCFS
                                ? 0
                                : priorities[i];

                        waiting.Enqueue(
                            i,
                            (priorityKey, i)
                        );

                        inQueue++;

                        if (measuring)
                            maxQueue = Math.Max(maxQueue, inQueue);

                        Log(e.Time, SimEventType.Arrival, i, -1);
                    }
                }

                MarkQueue(e.Time);

                // Schedule the next customer arrival.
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
                int cust = e.Customer;
                int server = e.Server;

                // Close the customer's final service period.
                CloseServiceSegment(cust, server, e.Time);

                remainingService[cust] = 0;

                // Record final completion time.
                endT[cust] = e.Time;

                departed++;
                inSystem--;

                // Release the server.
                busy[server] = false;
                activeCustomer[server] = -1;

                Log(
                    e.Time,
                    SimEventType.Departure,
                    cust,
                    server
                );

                // Select the next customer in the waiting queue.
                if (waiting.Count > 0)
                {
                    int nextCustomer = waiting.Dequeue();

                    inQueue--;

                    StartService(
                        nextCustomer,
                        server,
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

        // Create customer records.
        // The existing CustomerRecord structure is preserved.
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

        double sumWait = 0;
        double sumSys = 0;

        int waited = 0;
        int counted = 0;

        // Calculate customer-based statistics.
        // Warm-up customers are excluded.
        for (int i = warmup; i < n; i++)
        {
            double timeInSystem = endT[i] - arrivalT[i];

            // Waiting includes every interruption period.
            double wait = timeInSystem - totalService[i];

            sumWait += wait;
            sumSys += timeInSystem;

            if (wait > 1e-12)
                waited++;

            counted++;
        }

        // Server busy time was accumulated separately for every
        // continuous service period, including resumed service.

        var serverUtil = busyTime
            .Select(b => observed > 0
                ? Math.Min(1, b / observed)
                : 0)
            .ToArray();

        double util = serverUtil.Length > 0
            ? serverUtil.Average()
            : 0;

        double sumState = stateTime.Sum();

        // Return simulation results.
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
    /// Validates an inter-arrival time.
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
    /// Validates the simulation configuration.
    /// </summary>
    private static void Validate(SimulationConfig cfg, int customers)
    {
        if (cfg.Servers < 1 || cfg.Servers > 50)
            throw new ArgumentException(
                "Servers must be between 1 and 50."
            );

        if (!cfg.IsTraceReplay && customers < InputValidator.MinimumGeneratedCustomers)
            throw new ArgumentException(
                $"Number of generated customers must be at least {InputValidator.MinimumGeneratedCustomers}."
            );

        if (customers < 1)
            throw new ArgumentException("A simulation must include at least one customer.");

        if (cfg.Warmup < 0 || cfg.Warmup >= customers)
        {
            throw new ArgumentException(
                "Warm-up must be >= 0 and smaller than the number of customers."
            );
        }

        if (cfg.CustomerIds is not null &&
            cfg.CustomerIds.Count < customers)
        {
            throw new ArgumentException(
                "CustomerIds must have one entry per customer."
            );
        }

        if (cfg.MaxLoggedEvents < 0)
            throw new ArgumentException(
                "MaxLoggedEvents cannot be negative."
            );
    }
}

/// <summary>
/// Helper methods for creating independent random seeds.
/// </summary>
public static class Seeds
{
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
