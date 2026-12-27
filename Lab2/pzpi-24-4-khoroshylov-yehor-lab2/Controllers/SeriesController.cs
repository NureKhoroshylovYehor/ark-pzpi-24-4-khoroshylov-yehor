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
        if (input.ImpactMs > (input.ExpectedCount - 1) * input.IntervalMs)
            return BadRequest(Errors.Message(HttpContext, "invalid_impact"));
        var run = new MeasurementSeries
        {
            SampleId = sample.Id, UserId = Actor, DeviceId = device.Id, Source = device.Source,
            ExpectedCount = input.ExpectedCount, IntervalMs = input.IntervalMs, ImpactMs = input.ImpactMs,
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
        return Ok(new { run.Id, run.Source, run.IntervalMs, run.ExpectedCount, run.Addresses });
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
        var points = await recorder.Read(id);
        return Ok(new { run, points, missing = Recorder.Missing(run, points) });
    }

    private bool Allowed(MeasurementSeries run) => User.IsInRole("reviewer") || run.UserId == Actor;
}
