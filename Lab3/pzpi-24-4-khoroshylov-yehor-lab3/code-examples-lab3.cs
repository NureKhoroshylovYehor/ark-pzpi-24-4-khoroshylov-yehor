// Services/Analysis.cs — Лістинг 4.1 – Швидкість між сусідніми циклами
public static double? Speed(Point? previous, Point current, Func<Point, double?> read)
{
    if (previous == null || current.Seq != previous.Seq + 1)
        return null;
    double seconds = (current.ElapsedMs - previous.ElapsedMs) / 1000.0;
    if (seconds <= 0) return null;
    return (read(current) - read(previous)) / seconds;
}

// Controllers/SeriesController.cs — Лістинг 4.2 – Читання закритої серії
[Authorize(Roles = Readers), HttpGet("series/{id:int}/protocol")]
public async Task<IActionResult> Protocol(int id)
{
    var run = await db.Series.FindAsync(id);
    if (run == null) return NotFound();
    if (!Allowed(run)) return Forbid();
    if (run.EndUtc == null) return Clash("not_closed");
    return Ok(await recorder.Build(run));
}

// Controllers/AdminController.cs — Лістинг 4.3 – Захист останнього адміністратора
if (role == "admin" && (input.Blocked || input.Role != "admin"))
{
    var admins = await users.GetUsersInRoleAsync("admin");
    bool other = false;
    foreach (var a in admins)
        if (a.Id != id && !a.Blocked && !await users.IsLockedOutAsync(a))
            other = true;
    if (!other) return Clash("last_admin");
}

// Services/Analysis.cs — Лістинг А.1 – Статистичні показники каналу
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

// Services/Analysis.cs — Лістинг А.2 – Різниці та швидкості в межах серії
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

// Services/Recorder.cs — Лістинг А.3 – Визначення обмежень протоколу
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

// Controllers/PassportsController.cs — Лістинг Б.1 – Перевірка походження серій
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

// Controllers/PassportsController.cs — Лістинг Б.2 – Рішення рецензента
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

// Services/Analysis.cs — Лістинг Б.3 – Критерії сумісності повторів
public static bool Compatible(MeasurementSeries x, MeasurementSeries y) =>
    x.SampleId == y.SampleId && x.MaterialName == y.MaterialName &&
    x.LengthMm == y.LengthMm && x.WidthMm == y.WidthMm &&
    x.ThicknessMm == y.ThicknessMm && x.PointA == y.PointA &&
    x.PointB == y.PointB && x.Method == y.Method && x.Setup == y.Setup &&
    x.Source == y.Source && x.Addresses == y.Addresses &&
    x.ContactOk && y.ContactOk && x.Imported == y.Imported;

// Controllers/AdminController.cs — Лістинг В.1 – Зміна ролі та стану облікового запису
if (role != input.Role)
{
    if (!(await users.RemoveFromRoleAsync(u, role)).Succeeded ||
        !(await users.AddToRoleAsync(u, input.Role)).Succeeded)
        return Clash("constraint");
    await db.Log(Actor, "user.role", $"user/{id}/{input.Role}");
}
u.Blocked = input.Blocked;
if (!u.Blocked) { u.LockoutEnd = null; u.AccessFailedCount = 0; }
if (!(await users.UpdateSecurityStampAsync(u)).Succeeded)
    return Clash("constraint");
await db.Log(Actor, u.Blocked ? "user.block" : "user.enable", $"user/{id}");
return Ok(await Status(u));

// Services/Maintenance.cs — Лістинг В.2 – Копіювання і перевірка бази SQLite
using var original = Open(source, false);
using var target = Open(output, true);
Check expected;
var actor = "local/" + Environment.UserName;
if (restore)
{
    expected = JsonSerializer.Deserialize<Check>(
        File.ReadAllText(Path.Combine(args[2], "check.json")))!;
}
else expected = Inspect(original);
original.BackupDatabase(target);
var actual = Inspect(target);
if (actual != expected) throw new InvalidDataException("Invalid copy");
if (restore)
{
    using var restored = Context(target);
    // Відновлена база не приймає попередні сеанси користувачів.
    foreach (var user in restored.Users) user.SecurityStamp = Guid.NewGuid().ToString();
    restored.Log(null, "restore", actor).GetAwaiter().GetResult();
    if (Inspect(target) != expected) throw new InvalidDataException("restore");
}
else
{
    File.WriteAllText(Path.Combine(dest, "check.json"), JsonSerializer.Serialize(actual));
    using var db = Context(original);
    db.Log(null, "backup", actor).GetAwaiter().GetResult();
}
