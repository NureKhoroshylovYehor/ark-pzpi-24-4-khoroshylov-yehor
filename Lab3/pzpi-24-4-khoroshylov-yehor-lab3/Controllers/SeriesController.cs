namespace Thermal;

public class SeriesController(LabDb db, Recorder recorder) : Api
{
    [Authorize(Roles = "operator"), HttpPost("series")]
    public async Task<IActionResult> Create(Plan input)
    {
        var sample = await db.Samples.FindAsync(input.SampleId);
        var device = await db.Devices.FindAsync(input.DeviceId);
        if (sample == null || device == null) return NotFound();
        var addresses = await recorder.Addresses(device.Id);
        if (sample.IsArchived || !device.Enabled || addresses == null || device.Source != input.Source)
            return Clash("not_ready");
        int interval = input.IntervalMs ?? await Parameters.Interval(db);
        if (input.ImpactMs > (input.ExpectedCount - 1) * interval)
            return BadRequest(Errors.Message(HttpContext, "invalid_impact"));
        var run = new MeasurementSeries
        {
            SampleId = sample.Id, UserId = Actor, DeviceId = device.Id, Source = device.Source,
            ExpectedCount = input.ExpectedCount, IntervalMs = interval, Setup = input.Setup?.Trim() ?? "", ImpactMs = input.ImpactMs,
            Method = input.Method, PointA = input.PointA, PointB = input.PointB, ContactOk = input.ContactOk,
            Addresses = addresses, LengthMm = sample.LengthMm, WidthMm = sample.WidthMm,
            ThicknessMm = sample.ThicknessMm,
            MaterialName = await db.Materials.Where(x => x.Id == sample.MaterialId).Select(x => x.Name).SingleAsync()
        };
        db.Series.Add(run);
        await db.SaveChangesAsync();
        return Created($"/api/series/{run.Id}", run);
    }

    [Authorize(Roles = Readers), HttpGet("series")]
    public async Task<IActionResult> List([FromQuery] int? sampleId)
    {
        var query = db.Series.AsNoTracking();
        if (User.IsInRole("operator")) query = query.Where(x => x.UserId == Actor);
        if (sampleId != null) query = query.Where(x => x.SampleId == sampleId);
        return Ok(await query.OrderByDescending(x => x.Id).ToListAsync());
    }

    [Authorize(Roles = Readers), HttpGet("series/{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        var run = await db.Series.FindAsync(id);
        if (run == null) return NotFound();
        if (!Allowed(run)) return Forbid();
        return Ok(run);
    }

    [Authorize(Roles = "operator"), HttpPost("series/{id:int}/start")]
    public async Task<IActionResult> Start(int id)
    {
        var run = await db.Series.FindAsync(id);
        if (run == null) return NotFound();
        if (!Allowed(run)) return Forbid();
        if (run.State == "recording") return Ok(run);
        if (run.State != "prepared" || !run.ContactOk ||
            !await db.Samples.AnyAsync(x => x.Id == run.SampleId && !x.IsArchived) ||
            !await db.Devices.AnyAsync(x => x.Id == run.DeviceId && x.Enabled && x.Source == run.Source) ||
            await recorder.Addresses(run.DeviceId) != run.Addresses ||
            await db.Series.AnyAsync(x => x.DeviceId == run.DeviceId && x.State == "recording"))
            return Clash("not_ready");
        run.State = "recording";
        run.StartUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(run);
    }

    [Authorize(Roles = "device"), HttpGet("device/active")]
    public async Task<IActionResult> Active()
    {
        var run = await db.Series.SingleOrDefaultAsync(x => x.DeviceId == Actor && x.State == "recording");
        if (run == null) return NotFound();
        return Ok(new { run.Id, run.Source, run.IntervalMs, run.ExpectedCount, run.Addresses, run.ImpactMs });
    }

    [Authorize(Roles = "device"), HttpPost("series/{id:int}/measurements")]
    public async Task<IActionResult> Receive(int id, [FromBody] Point[] packet)
    {
        var run = await db.Series.FindAsync(id);
        if (run == null) return NotFound();
        if (run.DeviceId != Actor) return Forbid();
        if (packet.Length is < 1 or > 120 || packet.Any(p => p == null))
            return BadRequest(Errors.Message(HttpContext, "invalid_packet"));
        var error = await recorder.Append(run, packet);
        if (error is "closed" or "different_value") return Clash(error);
        if (error != null) return BadRequest(Errors.Message(HttpContext, error));
        return Ok(new { accepted = packet.Select(x => x.Seq).Distinct() });
    }

    [Authorize(Roles = "operator"), HttpPost("series/{id:int}/finish")]
    public async Task<IActionResult> Finish(int id, [FromQuery] bool abort = false)
    {
        var run = await db.Series.FindAsync(id);
        if (run == null) return NotFound();
        if (!Allowed(run)) return Forbid();
        if (run.State != "recording" && !(abort && run.State == "prepared"))
            return Clash("wrong_state");
        var points = await recorder.Read(id);
        var missing = Recorder.Missing(run, points);
        run.State = abort || missing.Length > 0 ? "interrupted" : "completed";
        run.EndUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new { run.State, missing });
    }

    [Authorize(Roles = Readers), HttpGet("series/{id:int}/curve")]
    public async Task<IActionResult> Curve(int id)
    {
        var run = await db.Series.FindAsync(id);
        if (run == null) return NotFound();
        if (!Allowed(run)) return Forbid();
        return Ok(new { run.Source, points = await recorder.Read(id) });
    }

    [Authorize(Roles = Readers), HttpGet("series/{id:int}/protocol")]
    public async Task<IActionResult> Protocol(int id)
    {
        var run = await db.Series.FindAsync(id);
        if (run == null) return NotFound();
        if (!Allowed(run)) return Forbid();
        if (run.EndUtc == null) return Clash("not_closed");
        return Ok(await recorder.Build(run));
    }

    [Authorize(Roles = Readers), HttpGet("series/{id:int}/statistics")]
    public async Task<IActionResult> Stats(int id)
    {
        var run = await db.Series.FindAsync(id);
        if (run == null) return NotFound();
        if (!Allowed(run)) return Forbid();
        return Ok(Analysis.Calculate(await recorder.Read(id), run.ExpectedCount));
    }

    [Authorize(Roles = Readers), HttpGet("series/compare")]
    public async Task<IActionResult> Compare([FromQuery] int[] ids, [FromQuery] int offsetMs = 0)
    {
        if (ids.Length is < 2 or > 30 || offsetMs < 0 || ids.Distinct().Count() != ids.Length)
            return BadRequest(Errors.Message(HttpContext, "invalid_input"));
        var rows = new List<Comparison>();
        foreach (int id in ids)
        {
            var run = await db.Series.FindAsync(id);
            if (run == null) return NotFound();
            if (!Allowed(run)) return Forbid();
            if (run.EndUtc == null) return Clash("not_closed");
            if (rows.Count > 0 && run.SampleId != rows[0].Run.SampleId)
                return Clash("unsuitable_series");
            var p = await recorder.Build(run);
            rows.Add(new(run, p.Statistics, Analysis.At(p, offsetMs)));
        }
        string? warning = rows.Any(x => !Analysis.Compatible(rows[0].Run, x.Run))
            ? "incompatible" : rows.Any(x => x.Run.State != "completed") ? "interrupted"
            : rows.Any(x => x.Run.ImpactMs == null) ? "unknown_impact"
            : rows.Any(x => x.H == null) ? "no_common_point" : null;
        var spread = warning == null ? Analysis.Spread(rows.Select(x => x.H).ToArray()) : null;
        return Ok(new { offsetMs, rows, warning, spread });
    }

    [Authorize(Roles = Readers), HttpPost("series/{id:int}/reference")]
    public async Task<IActionResult> Reference(int id, ReferenceInput input)
    {
        var run = await db.Series.FindAsync(id);
        if (run == null) return NotFound();
        if (!Allowed(run)) return Forbid();
        var point = await db.Measurements.FindAsync(id, input.Seq);
        if (point == null) return NotFound();
        var value = input.Channel switch { "A" => point.AC, "B" => point.BC, _ => point.CC };
        double? deviation = input.Stable && input.ElapsedMs == point.ElapsedMs
            ? value - input.ReferenceC : null;
        return Ok(new { deviation });
    }

    private bool Allowed(MeasurementSeries run) => User.IsInRole("reviewer") || run.UserId == Actor;
}
