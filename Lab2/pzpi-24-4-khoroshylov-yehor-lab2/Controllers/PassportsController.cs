namespace Thermal;

public class PassportsController(LabDb db) : Api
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
        if (runs.Any(x => x.SampleId != input.SampleId || x.State != "completed" ||
            !x.ContactOk || x.Source != runs[0].Source) ||
            await db.Measurements.AnyAsync(x => input.SeriesIds.Contains(x.SeriesId) && x.QualityFlags != 0))
            return Clash("unsuitable_series");

        int version = await db.Passports.Where(x => x.SampleId == input.SampleId)
            .MaxAsync(x => (int?)x.Version) ?? 0;
        var item = new SamplePassport
        {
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

    private IQueryable<SamplePassport> Visible()
    {
        if (User.IsInRole("reviewer")) return db.Passports;
        var mine = db.Series.Where(x => x.UserId == Actor).Select(x => x.Id);
        return db.Passports.Where(p => db.Links.Any(l => l.PassportId == p.Id && mine.Contains(l.SeriesId)));
    }
}
