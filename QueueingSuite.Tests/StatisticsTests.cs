using QueueingSuite.Core.Statistics;

namespace QueueingSuite.Tests;

public class StatisticsTests
{
    [Fact]
    public void Confidence_interval_uses_student_t()
    {
        var ci = ConfidenceInterval.Compute(new[] { 10.0, 12.0, 14.0, 11.0, 13.0 });
        Assert.Equal(12, ci.Mean, 9);
        Assert.Equal(2.7764 * 1.58114 / Math.Sqrt(5), ci.HalfWidth, 3);
        Assert.True(ci.HasInterval);
        Assert.False(ConfidenceInterval.Compute(new[] { 5.0 }).HasInterval);
    }

    [Fact]
    public void Descriptive_statistics()
    {
        var xs = new[] { 2.0, 4.0, 4.0, 4.0, 5.0, 5.0, 7.0, 9.0 };
        Assert.Equal(5, Descriptive.Mean(xs), 9);
        Assert.Equal(32.0 / 7, Descriptive.SampleVariance(xs), 9);
        Assert.Equal(32.0 / 7 / 25, Descriptive.SquaredCoefficientOfVariation(xs), 9);
    }
}
