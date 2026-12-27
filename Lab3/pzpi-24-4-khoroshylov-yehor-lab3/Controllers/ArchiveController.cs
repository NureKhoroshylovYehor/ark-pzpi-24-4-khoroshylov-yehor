using System.ComponentModel.DataAnnotations;
using System.Text;

namespace Thermal;

public record ArchiveRow(int Id, int UserId, [Required] string SampleCode,
    [Required] string MaterialName, [Required] string Addresses, [Required] Plan Plan,
    double LengthMm, double WidthMm, double ThicknessMm, string State, DateTime? StartUtc,
    DateTime EndUtc, [Required,MaxLength(10000)] Point[] Points);

public record Bundle(int Version, string Temperature, string Length, string Time,
    [Required,MinLength(1),MaxLength(30)] ArchiveRow[] Series);

[Authorize(Roles = Staff)]
public class ArchiveController(LabDb db, Recorder recorder) : Api
{
    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] int[] ids, [FromQuery] string format = "json")
    {
        if (ids.Length is < 1 or > 30 || ids.Distinct().Count() != ids.Length ||
            format is not ("json" or "csv")) return Invalid();
        var rows = new List<ArchiveRow>();
        var csv = new StringBuilder("seriesId,source,seq,elapsedMs,aC,bC,cC,qualityFlags\r\n");
        foreach (int id in ids)
        {
            var run = await db.Series.FindAsync(id);
            if (run == null) return NotFound();
            if (User.IsInRole("operator") && run.UserId != Actor) return Forbid();
            if (run.EndUtc == null) return Clash("not_closed");
            var p = await recorder.Build(run);
            var plan = new Plan(run.SampleId, run.DeviceId, run.Source, run.ExpectedCount,
                run.Method, run.PointA, run.PointB, run.ContactOk, run.IntervalMs, run.ImpactMs, run.Setup);
            rows.Add(new(id, run.UserId, p.SampleCode, run.MaterialName, run.Addresses, plan,
                run.LengthMm, run.WidthMm, run.ThicknessMm, run.State, run.StartUtc,
                run.EndUtc.Value, p.Points.ToArray()));
            if (format == "csv")
                foreach (var x in p.Points)
                    csv.Append(FormattableString.Invariant(
                        $"{id},{run.Source},{x.Seq},{x.ElapsedMs},{x.AC},{x.BC},{x.CC},{x.QualityFlags}\r\n"));
        }
        if (format == "csv") return File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv", "points.csv");
        return Ok(new Bundle(1, "°C", "mm", "ms", rows.ToArray()));
    }

    private IActionResult Invalid() => BadRequest(Errors.Message(HttpContext, "archive"));

    private async Task<bool> Valid(ArchiveRow row)
    {
        var p = row.Plan;
        if (row.Id <= 0 || row.Id == int.MaxValue || p.IntervalMs == null ||
            p.ImpactMs > (p.ExpectedCount - 1) * p.IntervalMs ||
            row.State is not ("completed" or "interrupted") ||
            row.EndUtc.Kind != DateTimeKind.Utc || row.StartUtc > row.EndUtc ||
            (row.StartUtc != null && row.StartUtc.Value.Kind != DateTimeKind.Utc) ||
            (row.StartUtc == null && row.Points.Length != 0) ||
            (row.State == "completed" && row.Points.Length != p.ExpectedCount) ||
            (row.StartUtc != null && !p.ContactOk)) return false;
        var sample = await db.Samples.FindAsync(p.SampleId);
        if (sample == null || sample.Code != row.SampleCode || sample.LengthMm != row.LengthMm ||
            sample.WidthMm != row.WidthMm || sample.ThicknessMm != row.ThicknessMm ||
            !await db.Materials.AnyAsync(x => x.Id == sample.MaterialId && x.Name == row.MaterialName) ||
            !await db.Users.AnyAsync(x => x.Id == row.UserId) ||
            !await db.Devices.AnyAsync(x => x.Id == p.DeviceId && x.Source == p.Source) ||
            await recorder.Addresses(p.DeviceId) != row.Addresses ||
            await db.Series.AnyAsync(x => x.Id == row.Id)) return false;
        int seq = 0, time = -1;
        foreach (var point in row.Points)
        {
            if (point == null || !Recorder.Valid(point, p.ExpectedCount) ||
                point.Seq <= seq || point.ElapsedMs <= time) return false;
            seq = point.Seq;
            time = point.ElapsedMs;
        }
        return true;
    }

    [Authorize(Roles = "admin"), HttpPost("admin/import")]
    public async Task<IActionResult> Import(Bundle bundle)
    {
        if (bundle.Version != 1 || bundle.Temperature != "°C" || bundle.Length != "mm" ||
            bundle.Time != "ms" || bundle.Series.Any(r => r == null)) return Invalid();
        var rejected = new List<int>();
        var seen = new HashSet<int>();
        foreach (var row in bundle.Series)
            if (!seen.Add(row.Id) || !await Valid(row)) rejected.Add(row.Id);
        if (rejected.Count > 0)
            return BadRequest(new { code = "archive", message = "Відхилено серії", rejected });

        // WriteTransaction охоплює перевірку, усі серії та журнал.
        foreach (var row in bundle.Series)
        {
            var p = row.Plan;
            db.Series.Add(new MeasurementSeries
            {
                Id = row.Id, UserId = row.UserId, Imported = true, SampleId = p.SampleId,
                DeviceId = p.DeviceId, Source = p.Source, Method = p.Method, Setup = p.Setup ?? "",
                IntervalMs = p.IntervalMs!.Value, ExpectedCount = p.ExpectedCount,
                ContactOk = p.ContactOk, PointA = p.PointA, PointB = p.PointB, ImpactMs = p.ImpactMs,
                State = row.State, StartUtc = row.StartUtc, EndUtc = row.EndUtc,
                Addresses = row.Addresses, MaterialName = row.MaterialName,
                LengthMm = row.LengthMm, WidthMm = row.WidthMm, ThicknessMm = row.ThicknessMm
            });
            foreach (var x in row.Points)
                db.Measurements.Add(new Measurement { SeriesId = row.Id, Seq = x.Seq,
                    ElapsedMs = x.ElapsedMs, AC = x.AC, BC = x.BC, CC = x.CC, QualityFlags = x.QualityFlags });
        }
        await db.Log(Actor, "import", string.Join(",", seen));
        return Ok(new { imported = seen.Count });
    }
}
