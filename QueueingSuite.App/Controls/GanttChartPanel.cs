
using System.Drawing.Drawing2D;
using QueueingSuite.Core.Models;

namespace QueueingSuite.App.Controls;

/// <summary>
/// Displays the simulation as a Gantt chart.
///
/// The complete timeline is divided into multiple horizontal rows
/// so simulations with many customers remain readable.
///
/// Supports:
/// - FCFS scheduling
/// - Non-preemptive priority scheduling
/// - Preemptive-resume priority scheduling
/// - Multiple service segments for interrupted customers
/// </summary>
internal sealed class GanttChartPanel : UserControl
{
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

    // Space reserved for time-axis labels.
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

        scrollPanel.Resize += (_, _) => UpdateCanvasSize();
    }

    /// <summary>
    /// Loads a simulation result and refreshes the chart.
    /// </summary>
    public void LoadResult(SimulationResult? simulationResult)
    {
        result = simulationResult;

        UpdateCanvasSize();
        canvas.Invalidate();
    }

    /// <summary>
    /// Calculates the height and width required by the chart.
    /// </summary>
    private void UpdateCanvasSize()
    {
        int serverCount = Math.Max(1, result?.Servers ?? 1);

        int sectionHeight =
            AxisHeight + serverCount * LaneHeight + SectionGap;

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

        // Priority 1 = Highest.
        private static readonly Color HighPriorityColor =
            Color.FromArgb(220, 70, 70);

        // Priority 2 = Medium.
        private static readonly Color MediumPriorityColor =
            Color.FromArgb(79, 102, 240);

        // Priority 3 = Lowest.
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
                DrawMessage(
                    graphics,
                    "Run a simulation to view the Gantt chart."
                );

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

            double sectionDuration = totalDuration / TimeSections;

            int sectionHeight =
                AxisHeight + serverCount * LaneHeight + SectionGap;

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

            // Draw server lanes.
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

                graphics.FillRectangle(
                    backgroundBrush,
                    laneBackground
                );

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
                    leftMargin +
                    (float)(i / (double)divisions * chartWidth);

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

            // Draw each customer's actual service periods.
            foreach (CustomerRecord customer in simulation.Customers)
            {
                // New simulation results should contain individual
                // service segments, especially for preemptive priority.
                //
                // Older results may not contain segments. In that case,
                // use the original Start-End interval.

                if (customer.ServiceSegments is { Count: > 0 })
                {
                    foreach (ServiceSegment segment in customer.ServiceSegments)
                    {
                        DrawServiceBlock(
                            graphics,
                            customer,
                            segment.Start,
                            segment.End,
                            segment.Server,
                            sectionStart,
                            sectionEnd,
                            leftMargin,
                            chartWidth,
                            laneTop,
                            serverCount,
                            customerFont
                        );
                    }
                }
                else
                {
                    // Backward compatibility with older results.
                    DrawServiceBlock(
                        graphics,
                        customer,
                        customer.Start,
                        customer.End,
                        customer.Server,
                        sectionStart,
                        sectionEnd,
                        leftMargin,
                        chartWidth,
                        laneTop,
                        serverCount,
                        customerFont
                    );
                }
            }
        }

        /// <summary>
        /// Draws one individual service segment.
        ///
        /// A customer interrupted by a higher-priority arrival will
        /// have multiple segments. Each segment is drawn separately.
        /// </summary>
        private void DrawServiceBlock(
            Graphics graphics,
            CustomerRecord customer,
            double serviceStart,
            double serviceEnd,
            int server,
            double sectionStart,
            double sectionEnd,
            float leftMargin,
            float chartWidth,
            int laneTop,
            int serverCount,
            Font customerFont)
        {
            // Validate server number.
            if (server < 0 || server >= serverCount)
                return;

            // Ignore invalid or empty service intervals.
            if (serviceEnd <= serviceStart)
                return;

            // Find the visible part of this service segment.
            double visibleStart = Math.Max(
                serviceStart,
                sectionStart
            );

            double visibleEnd = Math.Min(
                serviceEnd,
                sectionEnd
            );

            if (visibleEnd <= visibleStart)
                return;

            double sectionDuration = sectionEnd - sectionStart;

            if (sectionDuration <= 0)
                return;

            // Convert time values into chart coordinates.
            float x = leftMargin +
                (float)(
                    (visibleStart - sectionStart) /
                    sectionDuration *
                    chartWidth
                );

            float width = (float)(
                (visibleEnd - visibleStart) /
                sectionDuration *
                chartWidth
            );

            // Prevent extremely short blocks from disappearing.
            width = Math.Max(3, width);

            // Do not draw beyond the chart's right edge.
            float maximumWidth =
                leftMargin + chartWidth - x;

            width = Math.Min(width, maximumWidth);

            if (width <= 0)
                return;

            int y =
                laneTop + server * LaneHeight + 8;

            RectangleF customerBlock = new(
                x,
                y,
                width,
                20
            );

            Color blockColor =
                GetPriorityColor(customer.Priority);

            using Brush blockBrush =
                new SolidBrush(blockColor);

            graphics.FillRectangle(
                blockBrush,
                customerBlock
            );

            graphics.DrawRectangle(
                Pens.White,
                Rectangle.Round(customerBlock)
            );

            // Show customer ID when enough space is available.
            if (customerBlock.Width >= 24)
            {
                string customerLabel = $"C{customer.Id}";

                using Brush whiteBrush =
                    new SolidBrush(Color.White);

                graphics.DrawString(
                    customerLabel,
                    customerFont,
                    whiteBrush,
                    customerBlock.X + 3,
                    customerBlock.Y + 3
                );
            }
        }

        /// <summary>
        /// Priority mapping:
        /// 1 = Highest priority (red)
        /// 2 = Medium priority (blue)
        /// 3 = Lowest priority (green)
        /// </summary>
        private static Color GetPriorityColor(int priority)
        {
            return priority switch
            {
                1 => HighPriorityColor,
                2 => MediumPriorityColor,
                3 => LowPriorityColor,
                _ => MediumPriorityColor
            };
        }

        private void DrawMessage(
            Graphics graphics,
            string message)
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
