namespace Thermal;

public record Channel(int Received, int Valid, int Missing, double? Min, double? Max,
    double? Mean, double? Change);
public record Cycle(int Seq, int ElapsedMs, double? D, double? H, double? K,
    double? SpeedA, double? SpeedB, double? SpeedC);
public record Statistics(Channel A, Channel B, Channel C, Cycle[] Cycles);
public record Result(int SeriesId, Channel A, Channel B, Channel C, Cycle Last);
public record Comparison(MeasurementSeries Run, Statistics Statistics, double? H);
public record ReviewData(Result[] Results, int? OffsetMs, double? Spread);
public record Protocol(MeasurementSeries Run, string SampleCode, List<Point> Points,
    int[] Missing, Statistics Statistics, string[] Limitations, bool Eligible, string RulesVersion);

public static class Analysis
{
    public const string Rules = "thermal-1";

    private static Channel Summary(IEnumerable<double?> readings, int expected)
    {
        var all = readings.ToArray();
        var values = all.Where(t => t.HasValue).Select(t => t!.Value).ToArray();
        int n = values.Length;
        if (n == 0)
            return new(all.Length, 0, expected, null, null, null, null);
        return new(all.Length, n, expected - n, values.Min(), values.Max(),
            values.Average(), values[^1] - values[0]);
    }

    public static double? Speed(Point? previous, Point current, Func<Point, double?> read)
    {
        if (previous == null || current.Seq != previous.Seq + 1)
            return null;
        double seconds = (current.ElapsedMs - previous.ElapsedMs) / 1000.0;
        if (seconds <= 0) return null;
        return (read(current) - read(previous)) / seconds;
    }

    public static Statistics Calculate(List<Point> points, int expected)
    {
        var cycles = new List<Cycle>();
        Point? previous = null;
        foreach (var p in points)
        {
            cycles.Add(new(p.Seq, p.ElapsedMs, p.AC - p.BC, p.AC - p.CC, p.BC - p.CC,
                Speed(previous, p, x => x.AC), Speed(previous, p, x => x.BC),
                Speed(previous, p, x => x.CC)));
            previous = p;
        }
        return new(Summary(points.Select(p => p.AC), expected),
            Summary(points.Select(p => p.BC), expected),
            Summary(points.Select(p => p.CC), expected), cycles.ToArray());
    }

    public static bool Compatible(MeasurementSeries x, MeasurementSeries y) =>
        x.SampleId == y.SampleId && x.MaterialName == y.MaterialName &&
        x.LengthMm == y.LengthMm && x.WidthMm == y.WidthMm &&
        x.ThicknessMm == y.ThicknessMm && x.PointA == y.PointA &&
        x.PointB == y.PointB && x.Method == y.Method && x.Setup == y.Setup &&
        x.Source == y.Source && x.Addresses == y.Addresses &&
        x.ContactOk && y.ContactOk && x.Imported == y.Imported;

    public static double? At(Protocol p, int offset) => p.Statistics.Cycles
        .FirstOrDefault(c => (long)c.ElapsedMs - p.Run.ImpactMs == offset)?.H;

    public static double? Spread(double?[] values) =>
        values.Length < 2 || values.Any(h => h == null) ? null : values.Max() - values.Min();

    public static ReviewData? Review(List<Protocol> group)
    {
        if (group.Count == 0 || group.Any(p => !p.Eligible ||
            !Compatible(group[0].Run, p.Run))) return null;
        var results = group.Select(p => new Result(p.Run.Id, p.Statistics.A,
            p.Statistics.B, p.Statistics.C, p.Statistics.Cycles[^1])).ToArray();
        if (group.Count == 1) return new(results, null, null);
        // Останній спільний момент від початку впливу, без інтерполяції.
        HashSet<int>? common = null;
        foreach (var p in group)
        {
            if (p.Run.ImpactMs is not int t) return null;
            var times = p.Points.Where(x => x.ElapsedMs >= t).Select(x => x.ElapsedMs - t);
            if (common == null) common = times.ToHashSet();
            else common.IntersectWith(times);
        }
        if (common!.Count == 0) return null;
        int offset = common.Max();
        return new(results, offset, Spread(group.Select(p => At(p, offset)).ToArray()));
    }
}
