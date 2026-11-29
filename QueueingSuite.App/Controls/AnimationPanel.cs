
using QueueingSuite.Core.Models;

namespace QueueingSuite.App.Controls;

/// <summary>
/// Provides Play, Pause, Step and Restart controls,
/// along with the queue visualizer and Gantt chart.
/// </summary>
internal sealed class AnimationPanel : UserControl
{
    // Existing queue animation visualizer.
    private readonly QueueVisualizer visualizer = new()
    {
        Dock = DockStyle.Fill
    };

    // New Gantt chart displaying customer service timelines.
    private readonly GanttChartPanel ganttChart = new()
    {
        Dock = DockStyle.Fill
    };

    private readonly Button playButton =
        Theme.Button("▶  Play", Theme.Accent, Color.White, 96, 32);

    private readonly Button stepButton =
        Theme.Button("Step ▸", Theme.NavyLight, Color.White, 80, 32);

    private readonly Button restartButton =
        Theme.Button("⟲ Restart", Theme.NavyLight, Color.White, 92, 32);

    private readonly TrackBar speedBar = new()
    {
        Minimum = 1,
        Maximum = 40,
        Value = 10,
        TickStyle = TickStyle.None,
        Width = 180,
        AutoSize = false,
        Height = 28
    };

    private readonly Label speedLabel = new()
    {
        AutoSize = true,
        ForeColor = Theme.Ink,
        Font = Theme.Font(9f)
    };

    private readonly Label timeLabel = new()
    {
        AutoSize = true,
        ForeColor = Theme.Ink,
        Font = Theme.Font(10f, FontStyle.Bold)
    };

    /// <summary>
    /// Provides access to the queue visualizer.
    /// </summary>
    public QueueVisualizer Visualizer => visualizer;

    public AnimationPanel()
    {
        BackColor = Theme.Background;

        // ---------------------------------------------------------
        // TOP TOOLBAR
        // Contains playback controls and simulation speed settings.
        // ---------------------------------------------------------

        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 46,
            Padding = new Padding(8, 7, 8, 4),
            BackColor = Theme.Background,
            WrapContents = false
        };

        playButton.Margin = new Padding(0, 0, 6, 0);
        stepButton.Margin = new Padding(0, 0, 6, 0);
        restartButton.Margin = new Padding(0, 0, 18, 0);

        var speedCaption = new Label
        {
            Text = "Speed",
            AutoSize = true,
            ForeColor = Theme.Muted,
            Margin = new Padding(0, 8, 4, 0)
        };

        speedBar.Margin = new Padding(0, 3, 6, 0);
        speedLabel.Margin = new Padding(0, 8, 24, 0);
        timeLabel.Margin = new Padding(0, 7, 0, 0);

        bar.Controls.AddRange(new Control[]
        {
            playButton,
            stepButton,
            restartButton,
            speedCaption,
            speedBar,
            speedLabel,
            timeLabel
        });

        // ---------------------------------------------------------
        // MAIN CONTENT AREA
        // The queue visualizer is displayed above the Gantt chart.
        // ---------------------------------------------------------

        var contentLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Theme.Background,
            Padding = new Padding(4)
        };

        // The visualizer gets 55% of the available height.
        // The Gantt chart gets the remaining 45%.
        contentLayout.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100)
        );

        contentLayout.RowStyles.Add(
            new RowStyle(SizeType.Percent, 55)
        );

        contentLayout.RowStyles.Add(
            new RowStyle(SizeType.Percent, 45)
        );

        // Add the existing visualizer to the first row.
        contentLayout.Controls.Add(visualizer, 0, 0);

        // Add the new Gantt chart to the second row.
        contentLayout.Controls.Add(ganttChart, 0, 1);

        // Border around the complete content area.
        var frame = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(1),
            BackColor = Theme.Border
        };

        frame.Controls.Add(contentLayout);

        // Add the frame before the toolbar.
        Controls.Add(frame);
        Controls.Add(bar);

        // ---------------------------------------------------------
        // EVENT HANDLERS
        // ---------------------------------------------------------

        playButton.Click += (_, _) =>
        {
            if (visualizer.Playing)
                visualizer.Pause();
            else
                visualizer.Play();
        };

        stepButton.Click += (_, _) => visualizer.Step();

        restartButton.Click += (_, _) => visualizer.Reset();

        speedBar.ValueChanged += (_, _) => ApplySpeed();

        visualizer.StateChanged += (_, _) => RefreshLabels();

        ApplySpeed();
        RefreshLabels();
    }

    /// <summary>
    /// Loads the same simulation result into both visual components.
    /// </summary>
    public void LoadRun(SimulationResult? result)
    {
        // Load the simulation into the queue animation.
        visualizer.Load(result);

        // Load the simulation into the Gantt chart.
        ganttChart.LoadResult(result);

        RefreshLabels();
    }

    /// <summary>
    /// Starts playback for a specified number of events.
    /// Used by the headless snapshot mode.
    /// </summary>
    public void PlayFor(int events)
    {
        for (int i = 0; i < events; i++)
        {
            visualizer.Step();
        }
    }

    /// <summary>
    /// Converts the speed slider value into animation speed.
    /// </summary>
    private void ApplySpeed()
    {
        // Slider 1..40 maps to 0.1x..20x on a logarithmic scale.
        // A slider value of 10 represents normal speed (1x).
        visualizer.Speed = Math.Pow(
            10,
            (speedBar.Value - 10) / 15.0
        );

        speedLabel.Text = $"{visualizer.Speed:0.#}×";
    }

    /// <summary>
    /// Updates playback buttons and simulation statistics.
    /// </summary>
    private void RefreshLabels()
    {
        playButton.Text = visualizer.Playing
            ? "❚❚  Pause"
            : "▶  Play";

        playButton.Enabled =
            stepButton.Enabled =
            restartButton.Enabled =
            visualizer.HasData;

        timeLabel.Text = visualizer.HasData
            ? $"t = {visualizer.Time:0.###}    " +
              $"in system {visualizer.InSystem}    " +
              $"in queue {visualizer.InQueue}    " +
              $"served {visualizer.Served}"
            : "No simulation yet";
    }
}
