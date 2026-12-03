namespace ClaudeMonitoring.Core.Usage;

/// <summary>Thins a time series for drawing: a month of samples is ~17k points for a chart a few hundred pixels wide.</summary>
public static class ChartPoints
{
    /// <summary>
    /// Keeps, per column of <c>[from, to)</c>, the lowest and the highest point (in time order), so peaks and resets
    /// survive. <paramref name="points"/> must be ordered by <c>Ts</c>; short series are returned as they are.
    /// </summary>
    public static List<(long Ts, double Value)> Downsample(IReadOnlyList<(long Ts, double Value)> points, long from, long to, int columns)
    {
        if (columns <= 0 || to <= from || points.Count <= columns * 2) return [.. points];
        var result = new List<(long Ts, double Value)>(columns * 2);
        var i = 0;
        while (i < points.Count)
        {
            var column = Column(points[i].Ts);
            int lo = i, hi = i, j = i + 1;
            for (; j < points.Count && Column(points[j].Ts) == column; j++)
            {
                if (points[j].Value < points[lo].Value) lo = j;
                if (points[j].Value > points[hi].Value) hi = j;
            }
            result.Add(points[Math.Min(lo, hi)]);
            if (lo != hi) result.Add(points[Math.Max(lo, hi)]);
            i = j;
        }
        return result;

        int Column(long ts) => (int)Math.Clamp((ts - from) * columns / (to - from), 0, columns - 1);
    }
}
