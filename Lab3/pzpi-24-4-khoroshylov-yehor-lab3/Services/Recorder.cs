namespace Thermal;

public class Recorder(LabDb db)
{
    public async Task<string?> Addresses(int deviceId)
    {
        var sensors = await db.Sensors.Where(x => x.DeviceId == deviceId)
            .OrderBy(x => x.Channel).ToListAsync();
        return sensors.Count == 3 ? string.Join(",", sensors.Select(x => x.Address)) : null;
    }

    public Task<List<Point>> Read(int id) =>
        db.Measurements.AsNoTracking().Where(x => x.SeriesId == id)
            .OrderBy(x => x.Seq)
            .Select(x => new Point(x.Seq, x.ElapsedMs, x.AC, x.BC, x.CC, x.QualityFlags))
            .ToListAsync();

    public static int[] Missing(MeasurementSeries run, List<Point> points) =>
        Enumerable.Range(1, run.ExpectedCount).Except(points.Select(x => x.Seq)).ToArray();

    public static bool Valid(Point p, int count)
    {
        int flags = (p.AC == null ? 1 : 0) | (p.BC == null ? 2 : 0)
            | (p.CC == null ? 4 : 0);
        return p.Seq >= 1 && p.Seq <= count && p.ElapsedMs >= 0
            && (p.Seq == 1) == (p.ElapsedMs == 0)
            && InRange(p.AC) && InRange(p.BC) && InRange(p.CC)
            && p.QualityFlags == flags;
    }

    private static bool InRange(double? t) => t is null or (>= -55 and <= 125);

    public async Task<string?> Append(MeasurementSeries run, Point[] packet)
    {
        var all = (await Read(run.Id)).ToDictionary(x => x.Seq);
        foreach (var p in packet)
        {
            if (all.TryGetValue(p.Seq, out var saved))
            {
                if (saved != p) return "different_value";
                continue;
            }
            if (run.State != "recording") return "closed";
            if (!Valid(p, run.ExpectedCount)) return "invalid_point";
            all.Add(p.Seq, p);
            db.Measurements.Add(new Measurement
            {
                SeriesId = run.Id, Seq = p.Seq, ElapsedMs = p.ElapsedMs,
                AC = p.AC, BC = p.BC, CC = p.CC, QualityFlags = p.QualityFlags
            });
        }
        // Пакети можуть запізнюватися. Перевіряємо час у порядку номерів.
        int previous = -1;
        foreach (var p in all.Values.OrderBy(x => x.Seq))
        {
            if (p.ElapsedMs <= previous) return "invalid_time";
            previous = p.ElapsedMs;
        }
        await db.SaveChangesAsync();
        return null;
    }

    public async Task<Protocol> Build(MeasurementSeries run)
    {
        var points = await Read(run.Id);
        var missing = Missing(run, points);
        var notes = new List<string>();
        if (run.State != "completed") notes.Add("not_completed");
        if (missing.Length != 0) notes.Add("missing_cycles");
        if (!run.ContactOk) notes.Add("contact");
        if (points.Any(x => x.QualityFlags != 0)) notes.Add("missing_channel");
        if (run.Imported) notes.Add("external_archive");
        bool eligible = notes.Count == 0;
        if (run.Source == "simulated") notes.Add("simulation_only");
        if (run.ImpactMs == null) notes.Add("unknown_impact");
        var code = await db.Samples.Where(x => x.Id == run.SampleId)
            .Select(x => x.Code).SingleAsync();
        return new(run, code, points, missing, Analysis.Calculate(points, run.ExpectedCount),
            notes.ToArray(), eligible, Analysis.Rules);
    }
}
