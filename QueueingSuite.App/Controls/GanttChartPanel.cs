
using System.Drawing.Drawing2D;
using QueueingSuite.Core.Models;

namespace QueueingSuite.App.Controls;

/// <summary>
/// Displays the simulation as a Gantt chart.
/// The complete timeline is divided into multiple horizontal rows so
/// that simulations with 80 or more customers remain readable.
/// Each row represents a section of simulation time.
/// </summary>
internal sealed class GanttChartPanel : UserControl
{
    // A separate panel provides vertical scrolling for long simulations.
    private readonly Panel scrollPanel = new()
    {
        Dock = DockStyle.Fill,
        AutoScroll = true,
        BackColor = Color.White
    };

    private readonly GanttCanvas canvas;

    private SimulationResult? result;

    // Number of time sections used to divide the complete timeline.
    private const int TimeSections = 5;

    // Height allocated to each server lane.
    private const int LaneHeight = 38;

    // Space reserved for the time-axis labels.
    private const int AxisHeight = 30;

    // Space between consecutive time sections.
    private const int SectionGap = 16;

    public GanttChartPanel()
    {
        BackColor = Color.White;
        Dock = DockStyle.Fill;

        canvas = new GanttCanvas(this)
        {
            Location = Point.Empty,
            BackColor = Color.White
        };

        scrollPanel.Controls.Add(canvas);
        Controls.Add(scrollPanel);

        // Recalculate the canvas size whenever the panel is resized.
        scrollPanel.Resize += (_, _) => UpdateCanvasSize();
    }

    /// <summary>
    /// Loads a simulation result and refreshes the Gantt chart.
    /// </summary>
    public void LoadResult(SimulationResult? simulationResult)
    {
        result = simulationResult;

        UpdateCanvasSize();
        canvas.Invalidate();
    }

    /// <summary>
    /// Calculates the height and width required by the chart.
    /// The height increases with the number of time sections.
    /// </summary>
    private void UpdateCanvasSize()
    {
        int serverCount = Math.Max(1, result?.Servers ?? 1);

        int sectionHeight =
            AxisHeight + (serverCount * LaneHeight) + SectionGap;

        int totalHeight = TimeSections * sectionHeight + 20;

        int availableWidth = Math.Max(
            300,
            scrollPanel.ClientSize.Width -
            SystemInformation.VerticalScrollBarWidth
        );

        canvas.Size = new Size(availableWidth, totalHeight);
        canvas.Invalidate();
    }

    /// <summary>
    /// Custom drawing surface for the Gantt chart.
    /// </summary>
    private sealed class GanttCanvas : Control
    {
        private readonly GanttChartPanel owner;

        private static readonly Color HighPriorityColor =
            Color.FromArgb(220, 70, 70);

        private static readonly Color MediumPriorityColor =
            Color.FromArgb(79, 102, 240);

        private static readonly Color LowPriorityColor =
            Color.FromArgb(35, 160, 110);

        public GanttCanvas(GanttChartPanel parent)
        {
            owner = parent;

            DoubleBuffered = true;
            ResizeRedraw = true;

            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer,
                true
            );
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;

            SimulationResult? simulation = owner.result;

            if (simulation == null || simulation.Customers.Length == 0)
            {
                DrawMessage(graphics, "Run a simulation to view the Gantt chart.");
                return;
            }

            DrawChart(graphics, simulation);
        }

        /// <summary>
        /// Draws all time sections and their server lanes.
        /// </summary>
        private void DrawChart(
            Graphics graphics,
            SimulationResult simulation)
        {
            int serverCount = Math.Max(1, simulation.Servers);

            double startTime = simulation.StartTime;
            double endTime = simulation.EndTime;

            double totalDuration = Math.Max(
                0.000001,
                endTime - startTime
            );

            // Divide the simulation's total duration into equal time sections.
            double sectionDuration = totalDuration / TimeSections;

            int sectionHeight =
                AxisHeight + (serverCount * LaneHeight) + SectionGap;

            float leftMargin = 100;
            float rightMargin = 25;

            float chartWidth = Math.Max(
                150,
                Width - leftMargin - rightMargin
            );

            for (int section = 0; section < TimeSections; section++)
            {
                double sectionStart =
                    startTime + section * sectionDuration;

                double sectionEnd =
                    section == TimeSections - 1
                        ? endTime
                        : sectionStart + sectionDuration;

                int sectionTop = section * sectionHeight;

                DrawSection(
                    graphics,
                    simulation,
                    section,
                    sectionStart,
                    sectionEnd,
                    sectionTop,
                    leftMargin,
                    chartWidth,
                    serverCount
                );
            }
        }

        /// <summary>
        /// Draws one time section, including its time axis and server lanes.
        /// </summary>
        private void DrawSection(
            Graphics graphics,
            SimulationResult simulation,
            int sectionNumber,
            double sectionStart,
            double sectionEnd,
            int sectionTop,
            float leftMargin,
            float chartWidth,
            int serverCount)
        {
            using Font headingFont = Theme.Font(9.5f, FontStyle.Bold);
            using Font labelFont = Theme.Font(8f);
            using Font customerFont = Theme.Font(7.5f, FontStyle.Bold);

            using Brush textBrush = new SolidBrush(Theme.Ink);
            using Brush mutedBrush = new SolidBrush(Theme.Muted);
            using Pen gridPen = new Pen(Theme.Border, 1);

            // Section heading.
            graphics.DrawString(
                $"Timeline {sectionNumber + 1}: {sectionStart:0.##} - {sectionEnd:0.##}",
                headingFont,
                textBrush,
                leftMargin,
                sectionTop + 2
            );

            int laneTop = sectionTop + AxisHeight;

            // Draw each server lane.
            for (int server = 0; server < serverCount; server++)
            {
                int y = laneTop + server * LaneHeight;

                graphics.DrawString(
                    $"Server {server + 1}",
                    labelFont,
                    mutedBrush,
                    10,
                    y + 10
                );

                Rectangle laneBackground = new(
                    (int)leftMargin,
                    y + 3,
                    (int)chartWidth,
                    LaneHeight - 7
                );

                using Brush backgroundBrush =
                    new SolidBrush(Color.FromArgb(248, 249, 252));

                graphics.FillRectangle(backgroundBrush, laneBackground);

                graphics.DrawRectangle(
                    gridPen,
                    laneBackground
                );
            }

            // Draw time-axis divisions.
            const int divisions = 5;

            for (int i = 0; i <= divisions; i++)
            {
                double time =
                    sectionStart +
                    (sectionEnd - sectionStart) * i / divisions;

                float x =
                    leftMargin + (float)(i / (double)divisions * chartWidth);

                graphics.DrawLine(
                    gridPen,
                    x,
                    laneTop,
                    x,
                    laneTop + serverCount * LaneHeight
                );

                graphics.DrawString(
                    time.ToString("0.##"),
                    labelFont,
                    mutedBrush,
                    x - 12,
                    sectionTop + 18
                );
            }

            // Draw customer service blocks in their respective server lanes.
            foreach (CustomerRecord customer in simulation.Customers)
            {
                if (customer.Server < 0 || customer.Server >= serverCount)
                    continue;

                // Only draw the part of a customer's service that belongs
                // to the current time section.
                double visibleStart = Math.Max(
                    customer.Start,
                    sectionStart
                );

                double visibleEnd = Math.Min(
                    customer.End,
                    sectionEnd
                );

                // Skip customers who do not overlap this time section.
                if (visibleEnd <= visibleStart)
                    continue;

                float x = leftMargin +
                    (float)(
                        (visibleStart - sectionStart) /
                        (sectionEnd - sectionStart) *
                        chartWidth
                    );

                float width = (float)(
                    (visibleEnd - visibleStart) /
                    (sectionEnd - sectionStart) *
                    chartWidth
                );

                // Keep very short service blocks visible.
                width = Math.Max(3, width);

                int y =
                    laneTop + customer.Server * LaneHeight + 8;

                RectangleF customerBlock = new(
                    x,
                    y,
                    Math.Min(width, leftMargin + chartWidth - x),
                    20
                );

                Color blockColor = GetPriorityColor(customer.Priority);

                using Brush blockBrush = new SolidBrush(blockColor);

                graphics.FillRectangle(
                    blockBrush,
                    customerBlock
                );

                graphics.DrawRectangle(
                    Pens.White,
                    Rectangle.Round(customerBlock)
                );

                // Display the customer ID when enough space is available.
                if (customerBlock.Width >= 24)
                {
                    string customerLabel = $"C{customer.Id}";

                    using Brush whiteBrush = new SolidBrush(Color.White);

                    graphics.DrawString(
                        customerLabel,
                        customerFont,
                        whiteBrush,
                        customerBlock.X + 3,
                        customerBlock.Y + 3
                    );
                }
            }
        }

        /// <summary>
        /// Assigns a different color to each priority level.
        /// Priority: 3 = High, 2 = Medium, 1 = Low.
        /// </summary>
        private static Color GetPriorityColor(int priority)
        {
            return priority switch
            {
                3 => HighPriorityColor,
                1 => LowPriorityColor,
                _ => MediumPriorityColor
            };
        }

        private void DrawMessage(Graphics graphics, string message)
        {
            using Font font = Theme.Font(10f);
            using Brush brush = new SolidBrush(Theme.Muted);

            graphics.DrawString(
                message,
                font,
                brush,
                new PointF(20, 20)
            );
        }
    }
}
