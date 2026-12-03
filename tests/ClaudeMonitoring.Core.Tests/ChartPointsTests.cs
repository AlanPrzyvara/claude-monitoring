using ClaudeMonitoring.Core.Usage;

namespace ClaudeMonitoring.Core.Tests;

public class ChartPointsTests
{
    [Fact]
    public void ShortSeries_IsReturnedAsIs()
    {
        var points = new List<(long, double)> { (0, 1), (10, 2), (20, 3) };
        Assert.Equal(points, ChartPoints.Downsample(points, 0, 100, 10));
    }

    [Fact]
    public void KeepsLowAndHighOfEachColumn_InTimeOrder()
    {
        // 1000 points over 10 columns: a ramp 0..99 per column with a spike and a reset in column 3
        var points = Enumerable.Range(0, 1000).Select(i => ((long)i, (double)(i % 100))).ToList();
        points[350] = (350, 500);
        points[360] = (360, -1);
        var result = ChartPoints.Downsample(points, 0, 1000, 10);

        Assert.Equal(20, result.Count);
        Assert.Equal(result.OrderBy(p => p.Ts), result);
        Assert.Contains((350L, 500.0), result);
        Assert.Contains((360L, -1.0), result);
        Assert.Equal(500, result.Max(p => p.Value));
    }
}
