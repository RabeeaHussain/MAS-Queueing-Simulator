# QUEUE LAB: Project and Viva Guide

This guide explains the project from the user's action in the dashboard to the queueing equations and the event-driven simulator. The source links jump to the relevant implementation points.

## 1. What the project does

QUEUE LAB is a Windows Forms application for studying single-server and multi-server queues. A user selects a queue model, provides arrival rate `λ` and service rate `μ`, and chooses **Analytical**, **Simulation**, or **Compare** mode.

The analytical side evaluates queueing formulas. The simulation side generates or replays customer events over time and estimates the same performance measures from the resulting timeline. Compare mode presents both so that the approximation and finite-run error can be seen.

The application supports:

| Model | Arrival assumption | Service assumption | Formula |
|---|---|---|---|
| M/M/1 | Poisson | Exponential | Exact M/M/1 |
| M/M/c | Poisson | Exponential | Exact Erlang C |
| M/G/1 | Poisson | General | Exact Pollaczek–Khinchine |
| G/G/1 | General | General | Course approximation |
| M/G/c | Poisson | General | Allen–Cunneen approximation |
| G/G/c | General | General | Allen–Cunneen approximation |

In Kendall notation, **M** means memoryless/Poisson arrivals or exponential service; **G** means a general distribution; and **c** is the number of parallel servers. `λ` is arrivals per time unit, `μ` is the service rate of one server, and `cμ` is the total nominal service capacity for `c` identical servers.

## 2. Project map

| Area | Responsibility |
|---|---|
| [`QueueingSuite.App/Program.cs`](./QueueingSuite.App/Program.cs#L31) | Starts the WinForms message loop. |
| [`QueueingSuite.App/MainForm.cs`](./QueueingSuite.App/MainForm.cs#L32) | Builds the window, connects UI events, runs work, and sends results to display controls. |
| [`QueueingSuite.App/Controls/SidebarPanel.cs`](./QueueingSuite.App/Controls/SidebarPanel.cs#L658) | Reads dashboard choices and builds `QueueInputs`, including automatic customer count and fitted CVs. |
| [`QueueingSuite.Core/QueueRunner.cs`](./QueueingSuite.Core/QueueRunner.cs#L54) | Resolves inputs, selects the analytical formula, configures/runs the simulator, and compares outputs. |
| [`QueueingSuite.Core/Analytical/`](./QueueingSuite.Core/Analytical/) | Implements queueing formulas and the Poisson row-count cutoff. |
| [`QueueingSuite.Core/Simulation/SimulationEngine.cs`](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L49) | Runs the discrete-event simulation. |
| [`QueueingSuite.Core/Simulation/Distributions.cs`](./QueueingSuite.Core/Simulation/Distributions.cs#L270) | Implements random sampling and distribution construction. |
| [`QueueingSuite.Core/Data/`](./QueueingSuite.Core/Data/) | Loads CSV data, fits session parameters, and replays recorded customers. |
| [`QueueingSuite.Tests/`](./QueueingSuite.Tests/) | Tests formulas, event behavior, fitting, validation, and statistics. |

The Core project contains queueing logic and does not depend on WinForms. The App project handles Windows UI and display. This separation makes the analytical and simulation algorithms testable without opening the dashboard.

## 3. What happens when the user presses Run

The main path is:

```text
Run button
  -> SidebarPanel.TryReadInputs()
  -> MainForm.RunAsync()
  -> InputValidator.Validate()
  -> QueueRunner.Run()
  -> Resolve model/distributions
  -> Analyze selected queue model
  -> Run SimulationEngine (unless Analytical mode)
  -> Compare, if requested
  -> MainForm.Show()
  -> results, charts, animation, customer table
```

### Step-by-step source path

1. **Application startup.** `Program` starts `MainForm` in the WinForms event loop at [`Program.cs`](./QueueingSuite.App/Program.cs#L31). The form loads the default data file and connects the sidebar and display tabs in its [constructor](./QueueingSuite.App/MainForm.cs#L32).
2. **Button wiring.** The Run button is connected to `RunAsync`, Cancel calls the active cancellation token, and mode/input changes update the UI at [MainForm.cs line 84](./QueueingSuite.App/MainForm.cs#L84).
3. **Input conversion.** [`SidebarPanel.TryReadInputs`](./QueueingSuite.App/Controls/SidebarPanel.cs#L658) reads `λ`, `μ`, the selected model, and any selected data session. It creates a `QueueInputs` record; this is the boundary between the UI and Core.
4. **Validation.** [`MainForm.RunAsync`](./QueueingSuite.App/MainForm.cs#L146) first checks text parsing and then calls [`InputValidator.Validate`](./QueueingSuite.Core/InputValidator.cs#L34). Validation checks finite positive rates, supported server counts, customer limits, warm-up, replications, and distribution parameters. It produces errors that stop a run and warnings (such as `ρ ≥ 1`) that allow simulation to continue.
5. **Thread choice.** Analytical calculations run directly. Simulation and Compare run `QueueRunner.Run` inside `Task.Run`, so a long simulation does not block the UI; progress and cancellation are passed through at [MainForm.cs line 166](./QueueingSuite.App/MainForm.cs#L166).
6. **Core orchestration.** [`QueueRunner.Run`](./QueueingSuite.Core/QueueRunner.cs#L218) validates again so callers outside the UI receive the same protection. It resolves distributions, computes analytical output, optionally simulates, and optionally compares.
7. **Display.** [`MainForm.Show`](./QueueingSuite.App/MainForm.cs#L209) sends the result to the metric cards, formula table, charts, animation, customer table, and chi-square panel.

The dashboard starts in Compare mode and performs an initial run when the form is shown. Analytical mode also recalculates after input changes, using a short UI timer to avoid running on every keystroke.

## 4. Inputs, data fitting, and automatic customer count

### Rates and means

The relationship between a rate and its time distribution is:

```text
mean inter-arrival time = 1 / λ
mean service time      = 1 / μ
```

For generated data, the dashboard's visible rates are the values used to construct distributions. When a KFC data session is selected, the rates instead come from that session's observed arrival gaps and service times.

### Fitting the loaded data

[`AppData.LoadDefault`](./QueueingSuite.App/AppData.cs#L19) searches for the sample tandem CSV. [`CsvDataLoader.Parse`](./QueueingSuite.Core/Data/CsvDataLoader.cs#L24) maps the recognized CSV columns into customer observations and rejects malformed rows with a line number.

[`DataSessions.Split`](./QueueingSuite.Core/Data/DataSessions.cs#L34) creates Session 1 (arrival time at or before 90 minutes), Session 2 (after 90 minutes), and All data. [`DataSessions.Fit`](./QueueingSuite.Core/Data/DataSessions.cs#L45):

1. Sorts rows by arrival time and customer ID.
2. Finds adjacent arrival gaps.
3. Gets Queue 1 service times.
4. Computes `λ = 1 / mean gap` and `μ = 1 / mean service`.
5. Computes squared coefficients of variation `Ca²` and `Cs²`.

The variance uses the sample denominator `n - 1`; the coefficient calculation is `CV² = sample variance / mean²` in [`Descriptive`](./QueueingSuite.Core/Statistics/Descriptive.cs#L9). Thus `CV = √CV²`.

For synthetic general-distribution models, the dashboard fits CV from All data on each input read; when a KFC session is explicitly selected, it uses that session. A zero fitted CV selects deterministic times. The conversion is in [`SidebarPanel.TryReadInputs`](./QueueingSuite.App/Controls/SidebarPanel.cs#L712) and [`TryGetFittedCv`](./QueueingSuite.App/Controls/SidebarPanel.cs#L790). M/M models use exponential distributions, whose theoretical CV is 1, so they do not need a fitted CV.

For a Gamma distribution with mean `m` and CV `v`, [`DistributionFactory.Create`](./QueueingSuite.Core/Simulation/Distributions.cs#L270) sets:

```text
shape k = 1 / v²
scale θ = m · v²
E[X] = kθ = m
Var(X) = kθ² = m²v²
```

This preserves the requested mean while matching the fitted variability. The sampler uses the Gamma generator's Marsaglia–Tsang method. Exponential samples use inverse transform sampling; for a uniform random `U`, `X = -ln(1-U)/rate`.

### Poisson customer-row cutoff

The dashboard does not use a fixed customer count for generated runs. At [`SidebarPanel.cs line 750`](./QueueingSuite.App/Controls/SidebarPanel.cs#L750), it calls [`PoissonCountCutoff.CustomerRows`](./QueueingSuite.Core/Analytical/PoissonCountCutoff.cs#L10) with `λ`. The helper finds the smallest integer `rows` such that:

```text
P(N < rows) ≥ 0.99, where N ~ Poisson(λ)
```

The recurrence starts with `P(N=0)=e^-λ` and calculates each next probability as:

```text
P(N=k) = P(N=k-1) · λ/k
```

The cumulative sum stops when it reaches the target. Since rows are numbered from one and `P(N < rows) = P(N ≤ rows-1)`, the method returns `k + 1`. For very large means, where `e^-λ` may underflow, it uses a conservative normal-tail estimate.

**Example:** with `λ = 4` arrivals per time unit, the cutoff is 10 rows (covered by [`DataTests`](./QueueingSuite.Tests/DataTests.cs#L16)). The auto warm-up is `min(1000, rows / 10)`, so this example has one warm-up customer and nine counted customers. This is a cutoff over one time unit, not a promise of low statistical error; a small count can make simulated estimates noisy.

When replaying a selected KFC session, the simulator uses the number of rows in that recorded session instead of a Poisson-generated count. The dashboard path sets that count, warm-up, and session in [`SidebarPanel.TryReadInputs`](./QueueingSuite.App/Controls/SidebarPanel.cs#L747).

> **Automatic customer counts:** when a `QueueInputs` or `SimulationConfig` caller omits `Customers`, its default is zero and Core calculates the row count from the 99% Poisson cumulative cutoff using the resolved arrival rate. Explicit positive counts are preserved. Session replay uses the recorded session row count.

## 5. Analytical formulas

The model-to-calculator switch is in [`QueueRunner.Analyze`](./QueueingSuite.Core/QueueRunner.cs#L160). The calculators return both numeric values and a list of formula workings that the Results tab displays.

### M/M/1: exact single-server queue

Implemented by [`MM1Calculator.Compute`](./QueueingSuite.Core/Analytical/MM1Calculator.cs#L13). Let `ρ = λ/μ`; a steady state exists only when `ρ < 1`.

```text
P0 = 1 - ρ
P(n) = (1 - ρ)ρⁿ
P(wait) = ρ
L  = ρ / (1 - ρ)
Lq = ρ² / (1 - ρ)
W  = 1 / (μ - λ)
Wq = ρ / (μ - λ) = Lq / λ
```

`L` and `Lq` are mean customer counts; `W` and `Wq` are mean times. `P(wait)=ρ` follows from Poisson Arrivals See Time Averages (PASTA).

### M/M/c: exact Erlang C queue

Implemented by [`MMcCalculator.Compute`](./QueueingSuite.Core/Analytical/MMcCalculator.cs#L17). Define offered load `a=λ/μ` and per-server utilization `ρ=a/c=λ/(cμ)`.

```text
P0 = 1 / [ Σ(k=0..c-1) aᵏ/k! + aᶜ/(c!(1-ρ)) ]
P(wait) = [aᶜ/(c!(1-ρ))] P0                 (Erlang C)
Lq = P(wait)ρ/(1-ρ)
Wq = Lq/λ
W  = Wq + 1/μ
L  = Lq + a
```

The summation is built iteratively instead of calculating large factorials, which helps numerical stability. The steady-state condition is `ρ < 1`.

### M/G/1: exact Pollaczek–Khinchine formula

Implemented by [`MG1Calculator.Compute`](./QueueingSuite.Core/Analytical/MG1Calculator.cs#L17). The service distribution may be general, but its mean and variance are required.

```text
E[S] = 1/μ
ρ = λE[S]
Lq = [λ² Var(S) + ρ²] / [2(1-ρ)]
Wq = Lq/λ
W  = Wq + E[S]
L  = λW
```

Equivalently, `Wq = [ρ/(1-ρ)] [(1+Cs²)/2] E[S]`. If `Cs²=1`, the result agrees with M/M/1; if `Cs²=0`, it is M/D/1.

### G/G/1: course approximation

Implemented by [`GG1Calculator.Compute`](./QueueingSuite.Core/Analytical/GG1Calculator.cs#L17). This is an approximation, not an exact closed-form solution:

```text
ρ = λE[S]
Lq ≈ ρ²(1+Cs²)(Ca²+ρ²Cs²)
     / [2(1-ρ)(1+ρ²Cs²)]
Wq = Lq/λ
W  = Wq + E[S]
L  = λW
P0 = 1 - ρ
```

Here `Ca²` is the squared CV of inter-arrival times and `Cs²` is the squared CV of service times. The code intentionally reports an approximation label.

### M/G/c and G/G/c: Allen–Cunneen approximation

Implemented by [`MGcCalculator`](./QueueingSuite.Core/Analytical/MGcCalculator.cs#L9). The calculator first obtains the M/M/c Erlang-C waiting time, then applies a variability factor:

```text
Wq(G/G/c) ≈ [(Ca² + Cs²)/2] · Wq(M/M/c)
W  = Wq + E[S]
Lq = λWq
L  = λW
```

For M/G/c, arrivals are Poisson, so `Ca²=1`. For G/G/c, the fitted arrival variability is used. `P0` and `P(wait)` are inherited approximately from the M/M/c baseline. These models are marked as approximations.

### Stability and Little's law

For one server, `ρ=λE[S]`; for `c` servers, `ρ=λE[S]/c`. If `ρ ≥ 1`, the analytical calculators return an unstable result without steady-state averages. The UI can still show the simulation, because a finite simulation can be run even when the queue is overloaded.

The calculators include the consistency identities:

```text
L = λW
Lq = λWq
W = Wq + E[S]
```

These are Little's law and its service-time decomposition. The app writes substituted expressions into `AnalyticalResult.Workings`; the UI displays them in [`ResultsPanel.ShowRun`](./QueueingSuite.App/Controls/ResultsPanel.cs#L86).

## 6. Discrete-event simulator: the most important part

The simulator advances from one event time to the next. It does **not** advance the clock in tiny fixed increments. This is called a discrete-event simulation (DES).

### Event types and ordering

[`SimulationEngine.Run`](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L49) owns the complete simulation. Each future event stores a time, type, customer index, server, and generation number in [`FutureEvent`](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L38). A .NET priority queue orders events by `(time, type, insertion sequence)` at [SimulationEngine.cs line 78](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L78). Departure events have a lower type value than arrival events, so a departure is processed first if both occur at exactly the same time.

### Initialization

At the start of `Run`:

1. The configuration is checked for valid server count, customer count, warm-up, IDs, and event-log limit.
2. A seed is taken from the config or generated randomly.
3. Separate random streams are created for arrivals, service, and customer priorities. The stream seeds are derived from the base seed so changing one kind of draw does not shift all the others.
4. Per-customer arrays are allocated for arrival, start, end, server assignment, required/remaining service, and total service received.
5. Queue/system counters and time-integral accumulators are initialized.

These operations are grouped near the beginning of [`SimulationEngine.Run`](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L49); seed mixing is in [`Seeds.Mix`](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L733).

### The first arrival and event loop

The first arrival is scheduled after one sampled inter-arrival gap. The main loop then repeatedly removes the earliest event ([`while (fel.Count > 0)`](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L305)):

1. **Discard stale departures.** A preempted customer's old departure event is ignored if its generation no longer matches the server's current service generation.
2. **Advance time.** [`Advance(t)`](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L196) adds the current state multiplied by elapsed time to `areaN`, `areaNq`, and the appropriate system-state duration.
3. **Process arrival or departure.** The branches start at [SimulationEngine.cs line 337](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L337) and [line 510](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L510).
4. **Schedule the next event(s).** Arrivals sample another gap until the configured customer count has been generated; service starts schedule departure events.
5. **Continue until the event queue is empty.** This lets all already-arrived customers finish service after the final arrival.

### Arrival: find a server or wait

On an arrival:

- The engine records the arrival time and the number already in the system.
- When customer index equals `Warmup`, it starts the observation window. Customers with smaller indices are simulated but excluded from the measured customer averages.
- It selects the first free server. If one exists, `StartService` begins immediately.
- If all servers are busy, the customer joins a `PriorityQueue` for waiting customers.

In FCFS mode all waiting customers have the same priority key, and the customer index is the tie-breaker, preserving arrival order. In priority modes, a smaller priority number means a higher priority; priorities are assigned randomly when the run begins ([priority setup](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L70), [waiting queue](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L126)).

### Starting service and departures

[`StartService`](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L241) samples service time only the first time that customer receives service. It stores the required and remaining service, remembers the first service-start time, and schedules a departure at `current time + remaining service`.

At a departure, the engine closes the service segment, records the completion time, releases the server, and immediately starts the next waiting customer if one exists. If that customer was interrupted earlier, service resumes using its saved remaining service rather than drawing a new service time.

### Preemptive priority

Preemptive priority is **preemptive-resume**:

1. A new customer can interrupt only a strictly lower-priority customer already in service.
2. The engine subtracts the service already received from the interrupted customer's remaining service.
3. It closes the current service segment and increments a generation number, invalidating the old scheduled departure.
4. The interrupted customer and new arrival are queued by priority; the highest-priority one starts next.

The code for selecting/interruption is in the arrival branch around [SimulationEngine.cs line 366](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L366). The generation check happens before time advances at [line 311](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L311).

### Randomness and repeatability

An unprovided seed is generated by `Random.Shared`; then independent arrival, service, and priority random-number streams are created ([seed setup](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L61)). A fixed seed reproduces the same run, which is tested by [`Same_seed_reproduces_the_run_exactly`](./QueueingSuite.Tests/SimulationTests.cs#L139).

Examples of implemented samplers in [`Distributions.cs`](./QueueingSuite.Core/Simulation/Distributions.cs#L37):

- Exponential: inverse transform, `X=-ln(1-U)/rate`.
- Uniform: `X=a+(b-a)U`.
- Normal: Box–Muller, with negative time values rejected and redrawn.
- Gamma: Marsaglia–Tsang.
- Erlang: a sum of exponential phases.
- Empirical: sample an observed value with replacement.
- Sequence: return recorded values in order; used for trace replay.

For the dashboard's generated runs, a blank seed means results vary between runs. Set a seed in a programmatic config to reproduce a particular simulation.

## 7. How simulated performance measures are calculated

The simulator records both customer-level outcomes and time-weighted queue states. The measured observation window is `T = endTime - t0`, where `t0` is the arrival time of the first non-warm-up customer ([result calculation](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L583)).

| Measure | Simulation calculation | Meaning |
|---|---|---|
| `L` | `areaN / T` | Time-average customers in service plus waiting. |
| `Lq` | `areaNq / T` | Time-average customers waiting. |
| `W` | Mean of `departure - arrival` over counted customers. | Mean time in the system. |
| `Wq` | Mean of total waiting time over counted customers. | Mean time waiting for service. |
| Utilization | Mean server busy fraction, `busyTime(server)/T`. | Fraction of available server time spent busy. |
| `P(wait)` | Count with wait greater than a small tolerance divided by counted customers. | Fraction of customers who waited. |
| `P0` | Time in state zero divided by total observed state time. | Fraction of observation time the system was empty. |

Time-weighted `L` and `Lq` are accumulated in [`Advance`](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L196); final averages are assembled at [SimulationEngine.cs line 640](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L640). Customer waits account for interruptions using `time in system - total service received` at [line 598](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L598).

[`SimulationReport.Workings`](./QueueingSuite.Core/Simulation/SimulationReport.cs#L11) spells out these measurement formulas with the actual run's values. The simulation's measured `L` and `Lq` use time integrals; the analytical formulas are steady-state expectations, so they will not match exactly in a finite run.

## 8. Replications, confidence intervals, and comparison

[`ReplicationRunner.Run`](./QueueingSuite.Core/Simulation/ReplicationRunner.cs#L28) runs independent simulations. Replication 0 uses the base seed; later replications get mixed seeds. The first run keeps the detailed trace for the table and animation; later runs can skip trace storage to save memory.

[`ConfidenceInterval.Compute`](./QueueingSuite.Core/Statistics/ConfidenceInterval.cs#L16) calculates:

```text
mean ± t(1 - α/2, n - 1) · s / √n
```

It uses Student's t distribution and only reports a valid interval for at least two replications. The current dashboard sets one replication internally; the Core API supports more.

[`QueueRunner.Compare`](./QueueingSuite.Core/QueueRunner.cs#L288) computes percent error as:

```text
100 · (simulated - analytical) / analytical
```

If the analytical result is missing/unstable or is effectively zero, the percent error is left blank rather than producing a misleading number.

## 9. KFC data mode

There are two paths for data:

1. **Fit for model parameters.** A `SessionFit` supplies `λ`, `μ`, `Ca²`, and `Cs²`. When the user selects a session, the dashboard uses the session rates and gives the selected session to `QueueRunner`.
2. **Trace replay.** In simulation mode, [`TraceReplay.ToSimulationResult`](./QueueingSuite.Core/Data/TraceReplay.cs#L166) sorts the original rows, converts their arrival times to gaps, and wraps those gaps and service durations in `SequenceDistribution`. It sends the recorded row count and original customer IDs to `SimulationEngine`.

The event algorithm is reused, but the samples are recorded values rather than newly generated random samples. The KFC trace therefore has the same customer count as the chosen session. The session branch in [`QueueRunner.Run`](./QueueingSuite.Core/QueueRunner.cs#L243) chooses trace replay instead of generated replications.

The `KFC data` tab displays the fitted sessions and compares trace results with formulas. A session with `ρ ≥ 1` is unstable for steady-state formulas, but its finite recorded trace can still be replayed and reported.

## 10. UI outputs and export

The tabs are registered in [`MainForm`](./QueueingSuite.App/MainForm.cs#L67). After a run:

- **Results & formulas:** [`ResultsPanel.ShowRun`](./QueueingSuite.App/Controls/ResultsPanel.cs#L86) displays analytical values, simulation values, comparison error, warnings, and formula workings.
- **Queue animation:** replays `SimEvent` entries recorded by the simulator. The log has a configured maximum; a truncated animation log does not mean customer statistics were truncated.
- **Charts:** [`ChartsPanel.ShowRun`](./QueueingSuite.App/Controls/ChartsPanel.cs#L77) creates Lq-versus-utilization, Wq convergence, queue-length, waiting-time histogram, and server-utilization plots. The Lq curve comes from [`QueueRunner.LqVsRho`](./QueueingSuite.Core/QueueRunner.cs#L330).
- **Customers:** [`CustomersPanel`](./QueueingSuite.App/Controls/CustomersPanel.cs#L8) displays the first chosen number of rows; this display limit does **not** change how many customers were simulated.
- **CSV export:** [`SimulationReport.WriteCsv`](./QueueingSuite.Core/Simulation/SimulationReport.cs#L36) writes run metadata and comparison results followed by the full first-replication customer trace.
- **Chi-square:** [`ChiSquareTest`](./QueueingSuite.Core/Statistics/ChiSquareTest.cs#L42) uses Pearson's statistic `χ²=Σ(O-E)²/E`, degrees of freedom `k-1-m`, and merges cells until expected counts are at least 5. The tests cover generator validity, KFC data fit, and simulated-vs-theory state probabilities. “Fail to reject” means there is not enough evidence against the hypothesis; it does not prove the distribution is correct.

## 11. Worked viva example: M/M/1, λ=4, μ=6

**Theory**

```text
ρ  = λ/μ = 4/6 = 0.6667, so the queue is stable
P0 = 1 - ρ = 0.3333
L  = ρ/(1-ρ) = 2
Lq = ρ²/(1-ρ) = 1.3333
W  = 1/(μ-λ) = 0.5 time units
Wq = ρ/(μ-λ) = 0.3333 time units
```

Little's law confirms `L=λW=4×0.5=2` and `Lq=λWq=4×0.3333≈1.3333`.

**Simulation setup**

For generated data, the default `λ=4` gives a Poisson cutoff of 10 rows. One row is warm-up, leaving nine customers in the measured averages. The simulation will use exponential gaps with mean `1/4` and exponential service durations with mean `1/6`, then estimate `L`, `Lq`, `W`, `Wq`, utilization, `P0`, and `P(wait)` from events. A small run can differ substantially from the theoretical values; this is finite-sample noise, not a different formula.

## 12. Useful viva questions and short answers

**Why use both analytical formulas and simulation?**  
Formulas give steady-state predictions under assumptions; simulation follows individual events and supports general distributions, priority behavior, and recorded traces. Compare mode shows how close a finite run is to theory.

**What is the difference between `L` and `Lq`?**  
`L` counts everyone in the system, both waiting and in service. `Lq` counts only those waiting.

**What is the difference between `W` and `Wq`?**  
`W` includes queue wait plus service. `Wq` excludes service time.

**What does `ρ ≥ 1` mean?**  
The offered arrival load meets or exceeds total service capacity. No finite steady-state averages exist, so the analytical result is marked unstable; the finite simulation still runs.

**Why is M/G/1 exact but G/G/1 approximate?**  
M/G/1 has a known Pollaczek–Khinchine result using the service-time first two moments. The supported G/G/1 equation is a course approximation for general arrivals and service.

**Why use an event queue rather than a time-step loop?**  
Only event times change the system. Jumping directly to the next arrival/departure avoids processing empty time intervals and preserves event ordering.

**How do you reproduce a random run?**  
Use the same input and seed. The seed is split into independent arrival, service, and priority streams; a blank seed is random.

**What is warm-up for?**  
Initial customers are simulated to let the queue build to a more representative state, but their outcomes are excluded from measured customer averages. Time-based measurements start at the first counted customer's arrival.

## 13. Implementation caveats to know

- The Poisson cutoff treats `λ` as the Poisson mean over **one time unit**. It is not a requested precision or a recommended minimum sample size. At `λ=4`, it yields only 10 rows; therefore the dashboard's default simulation can be noisy.
- Both the sidebar and Core callers calculate customer rows automatically when no count is supplied. Direct `SimulationConfig` use derives λ from the mean inter-arrival time; explicit customer counts remain unchanged.
- The GUI currently uses one replication and an internal default of two servers for multi-server models. Core validation supports up to 50 servers and the replication runner supports multiple runs.
- The aggregate simulation metrics account for preemptive service interruptions via total service received. However, the customer-record construction at [SimulationEngine.cs line 572](./QueueingSuite.Core/Simulation/SimulationEngine.cs#L572) does not currently pass `TotalServiceTime` into `CustomerRecord`; the record's fallback `Service`/`Wait` properties are defined in [`SimulationModels.cs`](./QueueingSuite.Core/Models/SimulationModels.cs#L155). This can make individual customer-table wait/service values inaccurate for preemptive runs, even though aggregate metrics use the tracked service total.
- The GUI is WinForms and requires Windows. The project can be compiled with Windows targeting elsewhere, but the desktop UI requires the Windows Desktop runtime.

## 14. Tests and how to run them

On Windows with the .NET 8 SDK:

```powershell
dotnet build QueueingSuite.sln
dotnet test QueueingSuite.Tests/QueueingSuite.Tests.csproj
dotnet run --project QueueingSuite.App
```

Examples of test intent:

- [`AnalyticalTests`](./QueueingSuite.Tests/AnalyticalTests.cs#L16): compare formulas with hand calculations and check Little's law.
- [`SimulationTests`](./QueueingSuite.Tests/SimulationTests.cs#L139): fixed-seed repeatability, warm-up, event ordering, metrics, and cancellation.
- [`QueueRunnerTests`](./QueueingSuite.Tests/QueueRunnerTests.cs#L167): fitted KFC rates and trace replay.
- [`DataTests`](./QueueingSuite.Tests/DataTests.cs#L16): Poisson cutoff, CSV parsing, data fitting, and trace behavior.
- [`StatisticsTests`](./QueueingSuite.Tests/StatisticsTests.cs#L18): random-generator and chi-square behavior.
