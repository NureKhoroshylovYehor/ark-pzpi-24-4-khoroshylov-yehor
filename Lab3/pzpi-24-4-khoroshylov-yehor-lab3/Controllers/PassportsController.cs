namespace Thermal;

public class PassportsController(LabDb db, Recorder recorder) : Api
{
    [Authorize(Roles = "operator"), HttpPost("passports")]
    public async Task<IActionResult> Create(Draft input)
    {
        if (input.SeriesIds.Distinct().Count() != input.SeriesIds.Length)
            return BadRequest(Errors.Message(HttpContext, "repeated_series"));
        var runs = await db.Series.Where(x => input.SeriesIds.Contains(x.Id)).ToListAsync();
        if (runs.Count != input.SeriesIds.Length || !await db.Samples.AnyAsync(x => x.Id == input.SampleId))
            return NotFound();
        if (runs.Any(x => x.UserId != Actor)) return Forbid();
        var data = await Summarize(runs, input.SampleId, Actor, runs[0].Source);
        if (data == null) return Clash("unsuitable_series");

        int version = await db.Passports.Where(x => x.SampleId == input.SampleId)
            .MaxAsync(x => (int?)x.Version) ?? 0;
        var item = new SamplePassport
        {
            AuthorId = Actor, Snapshot = data, RulesVersion = Analysis.Rules,
            SampleId = input.SampleId, Version = version + 1, Source = runs[0].Source,
            Summary = input.Summary, Conditions = input.Conditions, Limitations = input.Limitations
        };
        db.Passports.Add(item);
        await db.SaveChangesAsync();
        foreach (var run in runs)
            db.Links.Add(new PassportSeries { PassportId = item.Id, SeriesId = run.Id, SampleId = item.SampleId });
        await db.SaveChangesAsync();
        return Created($"/api/passports/{item.Id}", new { passport = item, seriesIds = input.SeriesIds });
    }

    [Authorize(Roles = Readers), HttpGet("samples/{id:int}/passports")]
    public async Task<IActionResult> Versions(int id)
    {
        if (!await db.Samples.AnyAsync(x => x.Id == id)) return NotFound();
        return Ok(await Visible().Where(x => x.SampleId == id).OrderBy(x => x.Version).ToListAsync());
    }

    [Authorize(Roles = Readers), HttpGet("passports/{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        var item = await Visible().SingleOrDefaultAsync(x => x.Id == id);
        if (item == null) return NotFound();
        var ids = await db.Links.Where(x => x.PassportId == id).OrderBy(x => x.SeriesId)
            .Select(x => x.SeriesId).ToListAsync();
        return Ok(new { passport = item, seriesIds = ids });
    }

    private async Task<string?> Summarize(List<MeasurementSeries> runs, int sample,
        int? author, string source)
    {
        var reports = new List<Protocol>();
        foreach (var run in runs.OrderBy(x => x.Id))
        {
            if (run.UserId != author || run.SampleId != sample || run.Source != source)
                return null;
            reports.Add(await recorder.Build(run));
        }
        var data = Analysis.Review(reports);
        return data == null ? null : System.Text.Json.JsonSerializer.Serialize(data);
    }

    [Authorize(Roles = "reviewer"), HttpPost("passports/{id:int}/return")]
    public async Task<IActionResult> Return(int id, Comment input)
    {
        var item = await db.Passports.FindAsync(id);
        if (item == null) return NotFound();
        if (item.AuthorId == Actor) return Forbid();
        if (item.State != "draft") return Clash("wrong_state");
        item.State = "returned";
        item.ReviewerId = Actor;
        item.Remark = input.Remark.Trim();
        await db.Log(Actor, "return", $"passport/{id}");
        return Ok(item);
    }

    [Authorize(Roles = "reviewer"), HttpPost("passports/{id:int}/approve")]
    public async Task<IActionResult> Approve(int id, Decision input)
    {
        var item = await db.Passports.FindAsync(id);
        if (item == null) return NotFound();
        if (item.AuthorId == Actor) return Forbid();
        if (item.State != "draft") return Clash("wrong_state");
        if (item.Source != (input.Demonstration ? "simulated" : "real"))
            return Clash("wrong_source");
        var ids = db.Links.Where(x => x.PassportId == id).Select(x => x.SeriesId);
        var runs = await db.Series.Where(x => ids.Contains(x.Id)).ToListAsync();
        var data = await Summarize(runs, item.SampleId, item.AuthorId, item.Source);
        if (data == null) return Clash("unsuitable_series");
        item.State = input.Demonstration ? "demo_approved" : "approved";
        item.ReviewerId = Actor;
        item.ApprovedUtc = DateTime.UtcNow;
        item.Snapshot = data;
        item.RulesVersion = Analysis.Rules;
        await db.Log(Actor, item.State, $"passport/{id}");
        return Ok(item);
    }

    private IQueryable<SamplePassport> Visible()
    {
        if (User.IsInRole("reviewer")) return db.Passports;
        var mine = db.Series.Where(x => x.UserId == Actor).Select(x => x.Id);
        return db.Passports.Where(p => db.Links.Any(l => l.PassportId == p.Id && mine.Contains(l.SeriesId)));
    }
}
