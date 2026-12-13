
using System.Globalization;
using QueueingSuite.Core;
using QueueingSuite.Core.Analytical;
using QueueingSuite.Core.Data;
using QueueingSuite.Core.Models;
using QueueingSuite.Core.Simulation;
using static QueueingSuite.Core.Models.Fmt;

namespace QueueingSuite.App.Controls;

internal enum StatusKind { Info, Good, Warning, Error }

/// <summary>
/// The dark navy sidebar: mode selector, model, queue discipline,
/// Lambda and Mu inputs, run controls and status.
/// Customer count and general-distribution CVs are calculated from the arrival rate and loaded data.
/// </summary>
internal sealed class SidebarPanel : Panel
{
    private sealed record KindItem(DistributionKind Kind, string Text)
    {
        public override string ToString() => Text;
    }

    private sealed class Group : Panel
    {
        public Label Caption { get; }
        public Control Input { get; }

        public Group(string caption, Control input, int inputHeight = 26)
        {
            Caption = new Label
            {
                Text = caption,
                ForeColor = Theme.SidebarText,
                Font = Theme.Font(8.5f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(0, 0)
            };

            Input = input;
            input.Location = new Point(0, 18);
            input.Size = new Size(240, inputHeight);

            Size = new Size(244, 19 + inputHeight + 6);
            Margin = new Padding(0, 0, 0, 2);

            Controls.Add(Caption);
            Controls.Add(input);
        }
    }

    private static readonly KindItem[] Kinds =
    {
        new(DistributionKind.Exponential, "Exponential"),
        new(DistributionKind.Deterministic, "Deterministic (constant)"),
        new(DistributionKind.Uniform, "Uniform"),
        new(DistributionKind.Normal, "Normal (truncated at 0)"),
        new(DistributionKind.Gamma, "Gamma"),
        new(DistributionKind.Erlang, "Erlang-k"),
        new(DistributionKind.Empirical, "Empirical (KFC data)")
    };

    private readonly Button[] modeButtons = new Button[2];

    private readonly ComboBox modelBox = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList
    };

    // FCFS, non-preemptive priority, or preemptive priority.
    private readonly ComboBox disciplineBox = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList
    };

    // The only numerical inputs shown to the user.
    private readonly TextBox lambdaBox = new() { Text = "4" };
    private readonly TextBox muBox = new() { Text = "6" };

    // Internal controls retained for compatibility with existing methods.
    private readonly NumericUpDown serversBox = new()
    {
        Minimum = 1,
        Maximum = 50,
        Value = 2
    };

    private readonly ComboBox arrKindBox = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList
    };

    private readonly TextBox arrCvBox = new() { Text = "1" };

    private readonly ComboBox svcKindBox = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList
    };

    private readonly TextBox svcCvBox = new() { Text = "1" };
    private readonly TextBox customersBox = new();
    private readonly TextBox warmupBox = new() { Text = "0" };
    private readonly TextBox seedBox = new() { Text = "" };
    private readonly TextBox repsBox = new() { Text = "1" };

    private readonly CheckBox useKfcBox = new()
    {
        Text = "Use KFC data (fit λ, μ; replay trace)",
        ForeColor = Theme.SidebarText,
        AutoSize = false
    };

    private readonly ComboBox sessionBox = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList
    };

    private readonly Label previewLabel = new()
    {
        ForeColor = Theme.SidebarText,
        Font = Theme.Font(8.5f),
        AutoSize = false
    };

    private readonly Label statusLabel = new()
    {
        ForeColor = Color.Gainsboro,
        Font = Theme.Font(9f),
        AutoSize = false
    };

    private readonly ProgressBar progressBar = new()
    {
        Minimum = 0,
        Maximum = 1000,
        Style = ProgressBarStyle.Continuous
    };

    private readonly Button runButton =
        Theme.Button("Run Simulation", Theme.Accent, Color.White, 150, 40);

    private readonly Button cancelButton =
        Theme.Button("Cancel", Theme.NavyLight, Color.White, 80, 40);

    private Group gLambda = null!;
    private Group gMu = null!;
    private Group gServers = null!;
    private Group gArrKind = null!;
    private Group gArrCv = null!;
    private Group gSvcKind = null!;
    private Group gSvcCv = null!;
    private Group gCustomers = null!;
    private Group gWarmup = null!;
    private Group gSeed = null!;
    private Group gReps = null!;
    private Group gSession = null!;

    // ================================================================
    // Internal simulation settings
    // ================================================================

    // Initial customers excluded from the measured statistics.
    private const int InternalWarmupCustomers = 1_000;

    // Number of simulation replications.
    private const int InternalReplications = 1;

    // Default server count for multi-server models.
    // Single-server models use one server automatically.
    private const int InternalServers = 2;

    private AppData? data;
    private bool updating;

    public event EventHandler? RunClicked;
    public event EventHandler? CancelClicked;
    public event EventHandler? InputsChanged;
    public event EventHandler? ModeChanged;

    public RunMode Mode { get; private set; } = RunMode.Simulation;

    public SidebarPanel()
    {
        Dock = DockStyle.Left;
        Width = 296;
        BackColor = Theme.Navy;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            BackColor = Theme.Navy,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };

        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 158));

        layout.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100)
        );

        Controls.Add(layout);

        // ---- Header ----

        var header = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Navy
        };

        header.Controls.Add(new Label
        {
            Text = "QUEUE LAB",
            ForeColor = Color.White,
            Font = Theme.Font(19, FontStyle.Bold),
            Location = new Point(20, 14),
            AutoSize = true
        });

        header.Controls.Add(new Label
        {
            Text = "Queueing model simulator",
            ForeColor = Theme.SidebarText,
            Font = Theme.Font(8.5f),
            Location = new Point(22, 49),
            AutoSize = true
        });

        layout.Controls.Add(header, 0, 0);

        // ---- Scrolling Inputs ----

        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(20, 4, 4, 8),
            BackColor = Theme.Navy
        };

        layout.Controls.Add(flow, 0, 1);

        // ---- Mode selector ----

        var modeCaption = new Label
        {
            Text = "MODE",
            ForeColor = Theme.SidebarText,
            Font = Theme.Font(8.5f, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 2)
        };

        flow.Controls.Add(modeCaption);

        var modeRow = new Panel
        {
            Size = new Size(244, 34),
            Margin = new Padding(0, 0, 0, 8)
        };

        string[] modeNames =
        {
            "Analytical",
            "Simulation"
        };

        for (int k = 0; k < modeButtons.Length; k++)
        {
            int index = k;

            var b = Theme.Button(
                modeNames[k],
                Theme.NavyLight,
                Color.White,
                112,
                32
            );

            b.Location = new Point(k * 116, 0);
            b.Font = Theme.Font(8.5f, FontStyle.Bold);

            b.Click += (_, _) => SetMode((RunMode)index);

            modeButtons[k] = b;
            modeRow.Controls.Add(b);
        }

        flow.Controls.Add(modeRow);

        // ---- Queueing model selector ----

        modelBox.Items.AddRange(new object[]
        {
            "M/M/1",
            "M/M/c",
            "M/G/1",
            "G/G/1",
            "M/G/c",
            "G/G/c"
        });

        modelBox.SelectedIndex = 0;

        flow.Controls.Add(
            new Group("QUEUEING MODEL", modelBox)
        );

        // ---- Queue discipline selector ----

        disciplineBox.Items.AddRange(new object[]
        {
            "FCFS (First Come, First Served)",
            "Non-Preemptive Priority",
            "Preemptive Priority"
        });

        disciplineBox.SelectedIndex = 0;

        flow.Controls.Add(
            new Group("QUEUE DISCIPLINE", disciplineBox)
        );

        // ---- Input controls ----
        // Only Lambda and Mu will be visible.

        gArrKind = Add(flow, "ARRIVAL DISTRIBUTION", arrKindBox);
        gArrCv = Add(flow, "ARRIVAL CV (σ / mean)", arrCvBox);
        gLambda = Add(flow, "ARRIVAL RATE (λ)", lambdaBox);

        gSvcKind = Add(flow, "SERVICE DISTRIBUTION", svcKindBox);
        gSvcCv = Add(flow, "SERVICE CV (σ / mean)", svcCvBox);
        gMu = Add(flow, "SERVICE RATE (μ)", muBox);

        gServers = Add(flow, "NUMBER OF SERVERS (c)", serversBox);

        foreach (var combo in new[] { arrKindBox, svcKindBox })
        {
            combo.Items.AddRange(Kinds);
            combo.SelectedIndex = 0;
        }

        previewLabel.Size = new Size(240, 140);
        previewLabel.Margin = new Padding(0, 0, 0, 6);

        flow.Controls.Add(previewLabel);

        // Internal settings retained but hidden.
        gCustomers = Add(flow, "CUSTOMERS TO SIMULATE", customersBox);
        gWarmup = Add(flow, "WARM-UP CUSTOMERS (discarded)", warmupBox);
        gSeed = Add(flow, "RANDOM SEED (blank = random)", seedBox);
        gReps = Add(flow, "REPLICATIONS (>1 gives 95% CI)", repsBox);

        useKfcBox.Size = new Size(244, 24);
        useKfcBox.Margin = new Padding(0, 6, 0, 4);

        flow.Controls.Add(useKfcBox);

        gSession = Add(flow, "DATA SESSION", sessionBox);

        // ---- Bottom: Buttons, Progress and Status ----

        var bottom = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Navy,
            Padding = new Padding(20, 6, 12, 6)
        };

        runButton.Location = new Point(20, 8);
        cancelButton.Location = new Point(176, 8);
        cancelButton.Enabled = false;

        progressBar.SetBounds(20, 56, 240, 8);
        statusLabel.SetBounds(20, 70, 250, 86);

        bottom.Controls.AddRange(new Control[]
        {
            runButton,
            cancelButton,
            progressBar,
            statusLabel
        });

        layout.Controls.Add(bottom, 0, 2);

        // ---- Event Wiring ----

        modelBox.SelectedIndexChanged += (_, _) =>
        {
            ApplyVisibility();
            Changed();
        };

        disciplineBox.SelectedIndexChanged += (_, _) => Changed();

        arrKindBox.SelectedIndexChanged += (_, _) =>
        {
            ApplyVisibility();
            Changed();
        };

        svcKindBox.SelectedIndexChanged += (_, _) =>
        {
            ApplyVisibility();
            Changed();
        };

        useKfcBox.CheckedChanged += (_, _) =>
        {
            ApplyVisibility();
            Changed();
        };

        sessionBox.SelectedIndexChanged += (_, _) =>
        {
            ApplyVisibility();
            Changed();
        };

        serversBox.ValueChanged += (_, _) => Changed();

        foreach (var t in new[]
        {
            lambdaBox,
            muBox,
            arrCvBox,
            svcCvBox,
            customersBox,
            warmupBox,
            seedBox,
            repsBox
        })
        {
            t.TextChanged += (_, _) => Changed();

            t.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    RunClicked?.Invoke(this, EventArgs.Empty);
                }
            };
        }

        runButton.Click += (_, _) =>
            RunClicked?.Invoke(this, EventArgs.Empty);

        cancelButton.Click += (_, _) =>
            CancelClicked?.Invoke(this, EventArgs.Empty);

        SetMode(RunMode.Simulation, raise: false);
        ApplyVisibility();
    }

    private Group Add(
        FlowLayoutPanel flow,
        string caption,
        Control input)
    {
        var g = new Group(caption, input);
        flow.Controls.Add(g);
        return g;
    }

    // ================================================================
    // Public API
    // ================================================================

    public void SetData(AppData appData)
    {
        data = appData;
        appData.Changed += (_, _) => RefreshSessions();
        RefreshSessions();
    }

    private void RefreshSessions()
    {
        updating = true;

        int keep = Math.Max(0, sessionBox.SelectedIndex);

        sessionBox.Items.Clear();

        if (data is not null)
        {
            foreach (var s in data.Sessions)
                sessionBox.Items.Add(s.Name);
        }

        if (sessionBox.Items.Count > 0)
        {
            sessionBox.SelectedIndex = Math.Min(
                keep,
                sessionBox.Items.Count - 1
            );
        }

        updating = false;

        useKfcBox.Enabled = sessionBox.Items.Count > 0;

        ApplyVisibility();
        Changed();
    }

    public SessionFit? SelectedSession =>
        data is not null &&
        sessionBox.SelectedIndex >= 0 &&
        sessionBox.SelectedIndex < data.Sessions.Count
            ? data.Sessions[sessionBox.SelectedIndex]
            : null;

    public void SetStatus(string text, StatusKind kind)
    {
        statusLabel.Text = text;

        statusLabel.ForeColor = kind switch
        {
            StatusKind.Good => Color.FromArgb(150, 235, 190),
            StatusKind.Warning => Color.FromArgb(255, 214, 130),
            StatusKind.Error => Color.FromArgb(255, 150, 150),
            _ => Color.Gainsboro
        };
    }

    public string StatusText => statusLabel.Text;

    public void SetProgress(double fraction) =>
        progressBar.Value = (int)Math.Clamp(
            fraction * progressBar.Maximum,
            0,
            progressBar.Maximum
        );

    public void SetRunning(bool running)
    {
        runButton.Enabled = !running;
        cancelButton.Enabled = running;

        if (!running)
            progressBar.Value = 0;
    }

    public void SetMode(RunMode mode, bool raise = true)
    {
        Mode = mode;

        for (int k = 0; k < modeButtons.Length; k++)
        {
            bool on = (int)mode == k;

            modeButtons[k].BackColor =
                on ? Theme.Accent : Theme.NavyLight;

            modeButtons[k].ForeColor =
                on ? Color.White : Theme.SidebarText;
        }

        runButton.Text = mode switch
        {
            RunMode.Analytical => "Calculate",
            _ => "Run Simulation"
        };

        if (raise)
            ModeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Selects model and inputs programmatically.
    /// Used by headless snapshot mode and tests.
    /// </summary>
    public void Configure(
        ModelKind model,
        string lambda,
        string mu,
        int servers,
        string customers)
    {
        modelBox.SelectedIndex = (int)model;
        lambdaBox.Text = lambda;
        muBox.Text = mu;
        serversBox.Value = servers;
        customersBox.Text = customers;
    }

    public void ConfigureDistributions(
        DistributionKind arrival,
        string arrivalCv,
        DistributionKind service,
        string serviceCv)
    {
        arrKindBox.SelectedIndex =
            Array.FindIndex(Kinds, k => k.Kind == arrival);

        svcKindBox.SelectedIndex =
            Array.FindIndex(Kinds, k => k.Kind == service);

        arrCvBox.Text = arrivalCv;
        svcCvBox.Text = serviceCv;
    }

    public void SetUseKfc(bool on) =>
        useKfcBox.Checked = on;

    public void SelectSession(int index)
    {
        if (index >= 0 && index < sessionBox.Items.Count)
            sessionBox.SelectedIndex = index;
    }

    /// <summary>
    /// Selects the queue discipline programmatically.
    /// Index 0 = FCFS
    /// Index 1 = Non-preemptive Priority
    /// Index 2 = Preemptive Priority
    /// </summary>
    public void SetDiscipline(QueueDiscipline discipline)
    {
        disciplineBox.SelectedIndex = discipline switch
        {
            QueueDiscipline.PreemptivePriority => 2,
            QueueDiscipline.NonPreemptivePriority => 1,
            _ => 0
        };
    }

    /// <summary>
    /// Sets a text box by field name.
    /// Used by headless snapshot mode and tests.
    /// </summary>
    public void SetLambdaText(string text) =>
        lambdaBox.Text = text;

    public void SetReplicationsText(string text) =>
        repsBox.Text = text;

    // ================================================================
    // Reading Inputs
    // ================================================================

    /// <summary>
    /// Reads rates and creates inputs with a Poisson-based customer count and data-fitted CVs.
    /// </summary>
    public bool TryReadInputs(
        out QueueInputs inputs,
        out string? error)
    {
        inputs = new QueueInputs();
        error = null;

        var model = (ModelKind)modelBox.SelectedIndex;
        var session = useKfcBox.Checked ? SelectedSession : null;

        if (useKfcBox.Checked && session is null)
        {
            error = "Select a usable data session to fit λ and μ.";
            return false;
        }

        double lambda, mu;
        if (session is not null)
        {
            lambda = session.Lambda;
            mu = session.Mu;
        }
        else
        {
            // Read arrival and service rates unless they are fitted from a selected data session.
            if (!ParseDouble(lambdaBox.Text, "Arrival rate λ", out lambda, ref error) ||
                !ParseDouble(muBox.Text, "Service rate μ", out mu, ref error))
                return false;
        }

        // Both rates must be finite and positive.
        if (!double.IsFinite(lambda) || lambda <= 0)
        {
            error = "Arrival rate λ must be a finite number greater than zero.";
            return false;
        }

        if (!double.IsFinite(mu) || mu <= 0)
        {
            error = "Service rate μ must be a finite number greater than zero.";
            return false;
        }

        // Distribution assumptions:
        //
        // M/M models:
        // Exponential arrivals and exponential service.
        //
        // M/G models:
        // Exponential arrivals and Gamma service.
        //
        // G/G models:
        // Gamma arrivals and Gamma service.

        bool generalArrival =
            model is ModelKind.GG1 or ModelKind.GGc;

        bool generalService =
            model is ModelKind.MG1 or ModelKind.GG1
                or ModelKind.MGc or ModelKind.GGc;

        DistributionKind arrivalKind = generalArrival
            ? DistributionKind.Gamma
            : DistributionKind.Exponential;

        DistributionKind serviceKind = generalService
            ? DistributionKind.Gamma
            : DistributionKind.Exponential;

        double arrivalCv = 1.0;
        double serviceCv = 1.0;
        var cvFit = session ?? data?.Sessions.LastOrDefault(s => s.Name == "All data");

        if (generalArrival && !TryGetFittedCv(cvFit, service: false, out arrivalCv, out error))
            return false;
        if (generalService && !TryGetFittedCv(cvFit, service: true, out serviceCv, out error))
            return false;

        if (generalArrival && arrivalCv == 0)
            arrivalKind = DistributionKind.Deterministic;
        if (generalService && serviceCv == 0)
            serviceKind = DistributionKind.Deterministic;

        // Read selected scheduling discipline.
        QueueDiscipline discipline = disciplineBox.SelectedIndex switch
        {
            1 => QueueDiscipline.NonPreemptivePriority,
            2 => QueueDiscipline.PreemptivePriority,
            _ => QueueDiscipline.FCFS
        };

        // Build the input object passed to QueueRunner.
        int customers = session?.Count ?? Math.Max(InputValidator.MinimumGeneratedCustomers, PoissonCountCutoff.CustomerRows(lambda));
        int warmup = session is null
            ? Math.Min(InternalWarmupCustomers, customers / 10)
            : 0;

        inputs = new QueueInputs
        {
            Model = model,
            Discipline = discipline,

            Lambda = lambda,
            Mu = mu,

            // Single-server models automatically use one server.
            // Multi-server models use the internal default of two.
            Servers = InternalServers,

            ArrivalKind = arrivalKind,
            ArrivalCv = arrivalCv,

            ServiceKind = serviceKind,
            ServiceCv = serviceCv,

            Customers = customers,
            Warmup = warmup,

            // Null generates a random seed automatically.
            Seed = null,

            Replications = InternalReplications,

            // A selected session supplies fitted rates and is replayed rather than generated.
            Session = session,
            EmpiricalInterArrivals = null,
            EmpiricalServices = null
        };

        return true;
    }

    private static bool TryGetFittedCv(
        SessionFit? fit,
        bool service,
        out double cv,
        out string? error)
    {
        cv = 0;
        error = null;

        var observations = service ? fit?.Services : fit?.InterArrivals;
        if (fit is null || observations is null || observations.Count < 2)
        {
            error = "At least two loaded observations are required to fit the selected distribution CV.";
            return false;
        }

        double squaredCv = service ? fit.Cs2 : fit.Ca2;
        if (!double.IsFinite(squaredCv) || squaredCv < 0)
        {
            error = $"Could not calculate the {(service ? "service" : "arrival")} CV from the loaded data.";
            return false;
        }

        cv = Math.Sqrt(squaredCv);
        return true;
    }

    private static bool ParseDouble(
        string text,
        string name,
        out double value,
        ref string? error)
    {
        text = text.Trim();

        if (double.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.CurrentCulture,
                out value) ||
            double.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out value))
        {
            return true;
        }

        error = text.Length == 0
            ? $"{name} is empty. Type a number, e.g. 4 or 4.5."
            : $"{name}: '{text}' is not a number. Type a number, e.g. 4 or 4.5.";

        value = double.NaN;
        return false;
    }

    private static bool ParseInt(
        string text,
        string name,
        out int value,
        ref string? error)
    {
        text = text.Trim();

        if (int.TryParse(
            text,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out value))
        {
            return true;
        }

        error = text.Length == 0
            ? $"{name} is empty. Type a whole number."
            : $"{name}: '{text}' is not a whole number.";

        return false;
    }

    // ================================================================
    // Visibility and Preview
    // ================================================================

    private void Changed()
    {
        if (updating)
            return;

        UpdatePreview();
        InputsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyVisibility()
    {
        if (updating)
            return;

        updating = true;

        // Only Lambda and Mu are visible numerical inputs.
        gLambda.Visible = true;
        gMu.Visible = true;

        // Hide all automatically configured settings.
        gServers.Visible = false;

        gArrKind.Visible = false;
        gArrCv.Visible = false;

        gSvcKind.Visible = false;
        gSvcCv.Visible = false;

        gCustomers.Visible = false;
        gWarmup.Visible = false;
        gSeed.Visible = false;
        gReps.Visible = false;

        // KFC data replay is not part of this workflow.
        useKfcBox.Visible = false;
        gSession.Visible = false;

        // Both rates remain editable.
        gLambda.Input.Enabled = true;
        gMu.Input.Enabled = true;

        gLambda.Caption.Text = "ARRIVAL RATE (λ)";
        gMu.Caption.Text = "SERVICE RATE (μ)";

        updating = false;
    }

    /// <summary>
    /// Updates the parameter preview shown in the sidebar.
    /// </summary>
    private void UpdatePreview()
    {
        if (!TryReadInputs(out var inputs, out var err))
        {
            previewLabel.ForeColor =
                Color.FromArgb(255, 190, 150);

            previewLabel.Text = err ?? "";
            return;
        }

        try
        {
            var r = QueueRunner.Resolve(inputs);

            var lines = new List<string>
            {
                $"E[S] = {N(r.MeanService)}   Var(S) = {N(r.VarService)}   Cs² = {N(r.Cs2)}",

                (inputs.Model is ModelKind.GG1 or ModelKind.GGc)
                    ? $"λ = {N(r.Lambda)}   Ca² = {N(r.Ca2)}"
                    : $"λ = {N(r.Lambda)}",

                $"ρ = {N(r.Rho)}   Customers = {inputs.Customers:N0}" +
                (r.Rho >= 1 ? "   ⚠ unstable (ρ ≥ 1)" : "")
            };

            if (inputs.UsesKfcData)
            {
                lines.Add("Poisson CP: not used (recorded trace)");
            }
            else
            {
                lines.Add($"Poisson CP target ≥ {PoissonCountCutoff.DefaultTargetProbability.ToString("F6", CultureInfo.InvariantCulture)}");
                lines.Add($"Poisson CP achieved = {PoissonCountCutoff.CumulativeProbability(r.Lambda, inputs.Customers).ToString("F7", CultureInfo.InvariantCulture)}");
            }

            lines.Add(inputs.Model is ModelKind.MG1 or ModelKind.MGc
                ? $"Service distribution: {inputs.ServiceKind} (CV = {N(inputs.ServiceCv)})"
                : inputs.Model is ModelKind.GG1 or ModelKind.GGc
                    ? $"Arrival: {inputs.ArrivalKind} (CV = {N(inputs.ArrivalCv)}); service: {inputs.ServiceKind} (CV = {N(inputs.ServiceCv)})"
                    : "Arrival and service distributions: Exponential");

            previewLabel.ForeColor = r.Rho >= 1
                ? Color.FromArgb(255, 190, 120)
                : Theme.SidebarText;

            previewLabel.Text = string.Join("\n", lines);
        }
        catch (ArgumentException ex)
        {
            previewLabel.ForeColor =
                Color.FromArgb(255, 190, 150);

            previewLabel.Text = ex.Message;
        }
    }
}
