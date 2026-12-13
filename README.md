# QUEUE LAB – Queueing Model Simulator (C# / .NET 8 / WinForms)

A desktop dashboard for **M/M/1, M/M/c, M/G/1, G/G/1, M/G/c and G/G/c** queues. It shows
analytical formulas or discrete-event simulation results, with animated queue layout and charts. Generated runs use
at least five customers. It also fits the KFC measurements and
replays them through the same models.

*Course: Modeling & Simulation / Queueing Theory.*  Windows only (WinForms).

For a source-linked walkthrough of the simulator, formulas, data fitting, and viva questions, see the [Word guide](./PROJECT_GUIDE.docx) or its [Markdown source](./PROJECT_GUIDE.md).

| Analytical mode | Simulation mode |
|:--:|:--:|
| ![QUEUE LAB dashboard in Analytical mode](./screenshots/analytical-dashboard.png) | ![QUEUE LAB dashboard in Simulation mode](./screenshots/simulation-dashboard.png) |

---

## 1. Quick start

Requirements: Windows 10/11 and the **.NET 8 SDK** (a newer SDK also works – the projects target `net8.0`).
Free NuGet packages only: OxyPlot.WindowsForms (charts), MathNet.Numerics (distribution moments / t quantiles), xUnit (tests).

```bat
:: open a terminal in the QueueingSuite folder
dotnet run --project QueueingSuite.App          :: start the dashboard  (or double-click run-app.bat)
dotnet build QueueingSuite.sln                  :: 0 warnings, 0 errors
dotnet test                                     :: run the xUnit test suite
```

In VS Code: open the folder, `Terminal ▸ Run Task`, or just use the commands above. In Visual Studio: open `QueueingSuite.sln`, set
`QueueingSuite.App` as start-up project.

Headless UI smoke test (writes a PNG for each scenario, exits non-zero if a scenario throws):
```bat
dotnet run --project QueueingSuite.App -- --snapshot out
```

## 2. Solution layout

```
QueueingSuite.sln
  QueueingSuite.Core/        class library, net8.0, NO WinForms dependency  (all math lives here)
    Analytical/   MM1Calculator, MMcCalculator (Erlang C), MG1Calculator (Pollaczek-Khinchine), GG1Calculator (course formula; Allen-Cunneen helper)
    Simulation/   Distributions, SimulationEngine (event list, c servers, FCFS), ReplicationRunner, SimulationReport (workings, CSV)
    Statistics/   ConfidenceInterval, Descriptive
    Data/         CsvDataLoader (both formats), DataSessions (fit), TraceReplay, KfcComparison
    Models/       QueueInputs, AnalyticalResult, SimulationResult, Fmt
    QueueRunner.cs, InputValidator.cs   what the UI calls: typed inputs -> distributions, formulas, or simulation
  QueueingSuite.App/         WinForms dashboard (net8.0-windows): MainForm + Controls/*  (no queueing math)
  QueueingSuite.Tests/       xUnit test suite
  docs/   AUDIT.md   FORMULAS.md   TEST_REPORT.md
```
The two original folders (`current ui`, `all models`) are untouched. Their ideas live on: the dashboard look-and-feel in `Controls/*`, the trace replay in `Data/TraceReplay.cs`.

## 3. Using the dashboard

### Sidebar (dark navy)
* **Mode** – `Analytical` (formulas only; results update as you type) or `Simulation` (discrete-event run).
* **Model** and the arrival rate λ and service rate μ. The selected model determines whether arrivals and service are exponential or general:

  | Model | Arrival process | Service process |
  |---|---|---|
  | M/M/1 | Exponential | Exponential |
  | M/M/c | Exponential | Exponential |
  | M/G/1 | Exponential | General; CV fitted from loaded data |
  | G/G/1 | General; CV fitted from loaded data | General; CV fitted from loaded data |
  | M/G/c | Exponential | General; CV fitted from loaded data |
  | G/G/c | General; CV fitted from loaded data | General; CV fitted from loaded data |

  General-distribution CVs are calculated from the loaded observations on each run (sample CV = √(fitted CV²)); a zero fitted CV uses deterministic times. If no suitable observations are loaded, the app reports an error instead of substituting a fixed CV. The grey preview shows the resolved moments and utilization.
* **Customer rows** are determined automatically for every generated model using the Poisson cumulative probability for the entered arrival rate λ: the cutoff is the smallest row count for which P(N < rows) ≥ 0.999999, treating λ as the mean over one time unit, with a minimum of 5 generated customers. The sidebar displays the 0.999999 target and achieved cumulative probability to 7 decimal places. The limit is 2 000 000 rows. Warm-up is capped at 1 000 customers and scaled down to at most 10% of the run so small cutoffs remain valid.
  Core callers that omit `Customers` get the same automatic count (zero means automatic); explicit positive counts are preserved. Session replay uses the recorded session row count.
* **Use KFC data** – λ and μ are fitted from the chosen session, and *Simulation* replays that session's recorded customer rows instead of generating synthetic customers.
* **Run** (Enter also runs) and **Cancel**. Runs happen on a worker thread with a progress bar; the window never freezes.
  Errors are shown in red with a specific message (e.g. `Arrival rate λ: 'abc' is not a number`); ρ ≥ 1 is a warning, not a crash.

### Top: the six metric cards
Utilization (%), L, Lq, W, Wq, Customers served – plus a strip with ρ, P0, P(wait) and a badge:
**EXACT** (M/M/1, M/M/c, M/G/1), an approximation badge for G/G/1, M/G/c and G/G/c, or **UNSTABLE**.
Analytical mode shows formula values; Simulation mode shows simulated values (± CI when using replications).

### Tabs
1. **Results & formulas** – a table of measures with analytical and/or simulated values, plus the **Formula workings** panel:
   every formula with your numbers, e.g. `ρ = λ/μ = 4/6 = 0.6667`, `Lq = ρ²/(1−ρ) = 0.4444/0.3333 = 1.3333`, followed by how each simulated number was measured. Simulation intervals are shown when replications are enabled. There is no separate Compare tab or percentage-error score.
2. **Queue animation** – entrance → FIFO waiting line (capped, "+N more") → c server boxes → exit. Idle servers are green, busy ones amber (red when the line is long)
   and show the customer number. Play / Pause / Step / Restart and a speed slider replay the simulation's own event log. The log is capped at 30 000 events (≈ 10 000 customers).
3. **Charts** – (a) Lq vs ρ with the operating point (and the simulated point), (b) running mean of Wq vs customer number with the formula as a dashed line,
   (c) number in queue over time (step plot), (d) waiting-time histogram, (e) per-server utilization (M/M/c).
4. **Customers** – the first N customers (N adjustable) with arrival, start, wait, service, end, time in system and server;
   **Export CSV…** writes the inputs, the available analytical/simulation results (as `#` comment lines) and the **full** customer trace.
5. **KFC data** – loaded file, fitted λ, μ, ρ, Ca², Cs² for Session 1 / Session 2 / All, and every model side by side with the trace replay
   (unstable sessions are marked in red). This data view is retained; it is not a general-purpose Compare tab. `Open CSV…` loads either file format; `Use in dashboard` sends a session to the sidebar.

The current release does not include a chi-square goodness-of-fit feature or its related UI/backend logic. Distribution inputs and simulation remain available as described above.

## 4. The models – assumptions and how to read the results

| Model | Result | Assumptions |
|---|---|---|
| M/M/1 | **exact** | Poisson arrivals (rate λ), exponential service (rate μ), 1 server, FCFS, infinite queue |
| M/M/c | **exact** (Erlang C) | as above with c identical servers sharing one queue; ρ = λ/(cμ) |
| M/G/1 | **exact** (Pollaczek-Khinchine) | Poisson arrivals, any service distribution (only mean and variance matter), 1 server |
| G/G/1 | **approximation** (course formula) | any arrival and service distribution, 1 server; uses the supplied Lq formula |
| M/G/c | **approximation** (Allen–Cunneen) | Poisson arrivals, general service, c identical servers sharing one FCFS queue |
| G/G/c | **approximation** (Allen–Cunneen) | general arrivals and service, c identical servers sharing one FCFS queue |

* **ρ ≥ 1** means arrivals outpace service: no steady state exists. The formulas are then reported as *unstable* (cards say "unstable", never ∞/NaN) while the simulation still runs
  – its averages keep growing with the run length, so do not treat them as steady-state values.
* **P0** = probability the system is empty. **P(wait)** = probability an arriving customer waits (Erlang C for M/M/c; ρ for M/M/1 and M/G/1; not defined for G/G/1).
* **Time units** are whatever you type; the KFC data are in minutes.
* Simulation vs formula: the automatic Poisson cutoff is based on one time unit and can produce a small customer table, so simulated estimates can be noisy (especially Lq/Wq and when ρ is near 1). The larger runs in `docs/TEST_REPORT.md` are validation runs, not the dashboard's automatic row count.

### Simulation details
Discrete-event engine: future-event list (arrival, departure), c servers, one FCFS line, lowest-numbered idle server first.
L and Lq are **time-weighted** integrals, utilization is busy time ÷ (c·T), warm-up starts the observation window at the arrival of customer (warm-up + 1).
With M/M/c and light load the first servers are busier than the last – that is the dispatch rule, not an error. Full formulas: `docs/FORMULAS.md`.

## 5. KFC data – the two CSV files and the decision taken
`QueueingSuite.App/Data/kfc_tandem_data.csv` (columns `CustomerID, ArrivalMins, Q1StartMins, Q1EndMins, Q2EndMins, WaitQ1, ServiceQ1, ServiceQ2`) is the **source of truth** and is loaded
at start-up. The dashboard's old `kfc_data.csv` (`ArrivalMinutes, ObservedWaitMinutes, ServiceMinutes, Queue2Minutes`) is *not* a Queue-2 view of it: it is a differently timed,
internally consistent record of mostly the same 80 customers (details and numbers: `docs/AUDIT.md`). Both files can be opened (`Open CSV…`); malformed rows are rejected with the line number.

Queue 1 is the single-server queue the models are fitted to: λ = 1/mean arrival gap, μ = 1/mean service.
**Session 1** (arrival ≤ 90 min, 20 customers, ρ = 0.53) is stable; **Session 2** (60 customers, ρ = 1.095) is **unstable**;
**All data** mixes both regimes (and a 25-minute gap, which inflates Ca²), so interpret it with care.
The replay of the recorded rows gives Wq = 0.60 min for Session 1 while the recorded `WaitQ1` column averages 1.60 min: the file lists only a sample of the customers
(80 of 96 IDs), the missing customers also used the server. Both numbers are shown on the KFC tab.

## 6. Known limitations / open points
* Windows + .NET 8 only (WinForms). No PDF report (optional stretch not done); results export to CSV instead.
* Normal service/arrival times are truncated at 0; for large CV the actual mean differs from the typed one (a warning says so and the formulas use the actual moments).
* The event log (animation) is capped at 30 000 events; charts and tables use the whole run.
* Maximum 2 000 000 customers per run and 50 000 000 in total with replications (memory).
* G/G/1 uses an approximation (see §4).
* Single-run noise is real: use replications for tight agreement (see the test report).

