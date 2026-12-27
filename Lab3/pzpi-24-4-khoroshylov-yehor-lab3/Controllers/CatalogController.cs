namespace Thermal;

[Authorize(Roles = Staff)]
public class CatalogController(LabDb db) : Api
{
    [HttpGet("materials")]
    public async Task<IActionResult> Materials() =>
        Ok(await db.Materials.AsNoTracking().OrderBy(x => x.Name).ToListAsync());

    [HttpGet("materials/{id:int}")]
    public async Task<IActionResult> Material(int id) =>
        await db.Materials.FindAsync(id) is { } item ? Ok(item) : NotFound();

    [Authorize(Roles = "operator"), HttpPost("materials")]
    public async Task<IActionResult> AddMaterial(MaterialInput input)
    {
        var item = new Material { Name = input.Name.Trim() };
        db.Materials.Add(item);
        await db.SaveChangesAsync();
        return Created($"/api/materials/{item.Id}", item);
    }

    [Authorize(Roles = "operator"), HttpPut("materials/{id:int}")]
    public async Task<IActionResult> EditMaterial(int id, MaterialInput input)
    {
        var item = await db.Materials.FindAsync(id);
        if (item == null) return NotFound();
        item.Name = input.Name.Trim();
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpGet("samples")]
    public async Task<IActionResult> Samples([FromQuery] string? code)
    {
        var query = db.Samples.AsNoTracking();
        if (code != null)
        {
            string normalized = code.Trim().ToUpperInvariant();
            query = query.Where(x => x.Code == normalized);
        }
        return Ok(await query.OrderBy(x => x.Code).ToListAsync());
    }

    [HttpGet("samples/{id:int}")]
    public async Task<IActionResult> Sample(int id) =>
        await db.Samples.FindAsync(id) is { } item ? Ok(item) : NotFound();

    [Authorize(Roles = "operator"), HttpPost("samples")]
    public async Task<IActionResult> AddSample(NewSample input)
    {
        var code = input.Code.ToUpperInvariant();
        if (await db.Samples.AnyAsync(x => x.Code == code))
            return Clash("duplicate_code");
        if (!await db.Materials.AnyAsync(x => x.Id == input.Geometry.MaterialId))
            return NotFound();
        var item = new Sample { Code = code };
        SetGeometry(item, input.Geometry);
        db.Samples.Add(item);
        await db.SaveChangesAsync();
        return Created($"/api/samples/{item.Id}", item);
    }

    [Authorize(Roles = "operator"), HttpPut("samples/{id:int}")]
    public async Task<IActionResult> EditSample(int id, Dimensions input)
    {
        var item = await db.Samples.FindAsync(id);
        if (item == null || !await db.Materials.AnyAsync(x => x.Id == input.MaterialId))
            return NotFound();
        if (item.IsArchived || await Busy(id)) return Clash("sample_locked");
        SetGeometry(item, input);
        await db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Roles = "operator"), HttpPost("samples/{id:int}/archive")]
    public async Task<IActionResult> Archive(int id)
    {
        var item = await db.Samples.FindAsync(id);
        if (item == null) return NotFound();
        if (await Busy(id)) return Clash("sample_locked");
        item.IsArchived = true;
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpGet("devices")]
    public async Task<IActionResult> Devices() => Ok(await db.Devices.OrderBy(x => x.Id)
        .Select(x => new { x.Id, x.Serial, x.Source, x.Enabled }).ToListAsync());

    [HttpGet("devices/{id:int}/sensors")]
    public async Task<IActionResult> Sensors(int id)
    {
        if (!await db.Devices.AnyAsync(x => x.Id == id)) return NotFound();
        return Ok(await db.Sensors.Where(x => x.DeviceId == id).OrderBy(x => x.Channel).ToListAsync());
    }

    private Task<bool> Busy(int id) => db.Series.AnyAsync(x => x.SampleId == id &&
        (x.State == "prepared" || x.State == "recording"));

    private static void SetGeometry(Sample sample, Dimensions d)
    {
        sample.MaterialId = d.MaterialId;
        sample.LengthMm = d.LengthMm;
        sample.WidthMm = d.WidthMm;
        sample.ThicknessMm = d.ThicknessMm;
    }
}
