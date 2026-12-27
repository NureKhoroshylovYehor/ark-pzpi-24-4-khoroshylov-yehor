using System.Diagnostics;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

var folder = Directory.CreateTempSubdirectory("thermal-");
var secrets = new[] { "operator", "reviewer", "admin", "key" }
    .ToDictionary(x => x, x => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)) + "aZ7!");
using var port = new TcpListener(System.Net.IPAddress.Loopback, 0);
port.Start();
var url = $"http://{port.LocalEndpoint}";
port.Stop();
using var client = new HttpClient { BaseAddress = new Uri(url) };
Process? server = null;
var passed = 0;
string dbFile = Path.Combine(folder.FullName, "test.db");
async Task Maintain(string command, params string[] paths)
{
    var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
    start.ArgumentList.Add(Path.GetFullPath("bin/Debug/net10.0/Thermal.dll"));
    start.Environment["LAB_DB"] = dbFile;
    start.Environment.Remove("LAB_CERT");
    start.ArgumentList.Add("maintenance");
    start.ArgumentList.Add(command);
    foreach (var path in paths) start.ArgumentList.Add(path);
    using var process = Process.Start(start)!;
    await process.WaitForExitAsync();
    Check(process.ExitCode == 0, command);
}

async Task Start()
{
    var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
    start.ArgumentList.Add(Path.GetFullPath("bin/Debug/net10.0/Thermal.dll"));
    start.ArgumentList.Add("--urls");
    start.ArgumentList.Add(url);
    start.Environment["LAB_DB"] = dbFile;
    start.Environment.Remove("LAB_CERT");
    start.Environment["LAB_DEMO"] = "1";
    start.Environment["Logging__LogLevel__Default"] = "Error";
    foreach (var pair in secrets)
        start.Environment["LAB_" + pair.Key.ToUpperInvariant()] = pair.Value;
    server = Process.Start(start)!;
    for (int i = 0; i < 150 && !server.HasExited; i++)
    {
        try
        {
            if ((await client.GetAsync("/openapi.json")).IsSuccessStatusCode) return;
        }
        catch (HttpRequestException) { }
        await Task.Delay(200);
    }
    throw new Exception("Не вдалося запустити сервер");
}

void Stop()
{
    if (server is { HasExited: false })
    {
        server.Kill();
        server.WaitForExit();
    }
    server?.Dispose();
    server = null;
}

void Check(bool valid, string label)
{
    if (!valid) throw new Exception(label);
    Console.WriteLine($"{++passed:D2} OK  {label}");
}

async Task<JsonNode> Send(string method, string path, int expected, string? token = null, object? body = null)
{
    using var req = new HttpRequestMessage(new HttpMethod(method), "/api/" + path);
    if (token == "board") req.Headers.Add("X-Device-Key", secrets["key"]);
    else if (token != null) req.Headers.Add("Authorization", "Bearer " + token);
    if (body != null) req.Content = JsonContent.Create(body);
    using var res = await client.SendAsync(req);
    var text = await res.Content.ReadAsStringAsync();
    if ((int)res.StatusCode != expected)
        throw new Exception($"{method} {path}: {res.StatusCode}, expected {expected}. {text}");
    Check(true, $"{method} {path} -> {expected}");
    Contract.Response(method, path, expected, res.Content.Headers.ContentType?.MediaType, text);
    if (res.Content.Headers.ContentType?.MediaType == "text/csv") return JsonValue.Create(text)!;
    return text == "" ? new JsonObject() : JsonNode.Parse(text)!;
}

async Task<string> Login(string login) =>
    (await Send("POST", "auth/login", 200, null, new { login, password = secrets[login] }))["accessToken"]!.ToString();

try
{
    await Start();
    Check((await client.GetStringAsync("/swagger/index.html")).Contains("swagger-ui"), "Swagger UI");
    await Send("GET", "materials", 401);
    await Send("GET", "materials", 401, "invalid");
    await Send("POST", "auth/login", 401, null, new { login = "operator", password = "invalid" });
    var op = await Login("operator");
    var reviewer = await Login("reviewer");
    var admin = await Login("admin");
    await Send("GET", "users/me", 200, op);
    await Send("POST", "materials", 403, reviewer, new { name = "M" });
    await Send("GET", "materials/999", 404, op);
    var material = await Send("POST", "materials", 201, op, new { name = "Кераміка" });
    int mid = (int)material["id"]!;
    await Send("POST", "materials", 409, op, new { name = "Кераміка" });
    await Send("GET", "materials/" + mid, 200, op);
    await Send("PUT", "materials/" + mid, 204, op, new { name = "Кераміка К" });
    await Send("GET", "materials", 200, op);
    object Size(double t) => new { materialId = mid, lengthMm = 40, widthMm = 20, thicknessMm = t };
    object Sample(string code, double t) => new { code, geometry = Size(t) };
    await Send("POST", "samples", 400, op, Sample("BAD", 0));
    var sample = await Send("POST", "samples", 201, op, Sample("P-84", 2));
    Check((int)sample["id"]! == 1, "sample id");
    await Send("POST", "samples", 409, op, Sample("p-84", 2));
    await Send("PUT", "samples/1", 204, op, Size(2.5));
    await Send("GET", "samples/1", 200, op);
    var found = await Send("GET", "samples?code=p-84", 200, op);
    Check(found.AsArray().Count == 1 && (double)found[0]!["thicknessMm"]! == 2.5, "geometry");
    await Send("GET", "devices", 200, admin);
    Check((await Send("GET", "devices/1/sensors", 200, op)).AsArray().Count == 3, "A B C");
    object Plan(string source) => new { sampleId = 1, deviceId = 1, source, expectedCount = 3,
        method = "Модельний вплив", pointA = "Ліворуч", pointB = "Праворуч", contactOk = true, impactMs = 0 };
    await Send("POST", "series", 409, op, Plan("real"));
    await Send("POST", "series", 201, op, Plan("simulated"));
    await Send("POST", "series", 201, op, Plan("simulated"));
    await Send("GET", "series?sampleId=1", 200, op);
    await Send("GET", "series/1", 200, op);
    await Send("POST", "series/1/start", 200, op);
    await Send("POST", "series/2/start", 409, op);
    await Send("GET", "device/active", 200, "board");
    object Point(int seq, int elapsedMs, double? aC, double bC, int qualityFlags = 0)
        => new { seq, elapsedMs, aC, bC, cC = 21, qualityFlags };
    var a = Point(1, 0, 22, 22);
    var b = Point(2, 2000, 23, 22.5);
    var c = Point(3, 4000, 25, 24);
    const string path = "series/1/measurements";
    await Send("POST", path, 403, op, new[] { a });
    await Send("POST", path, 400, "board", new[] { Point(1, 0, 126, 22) });
    await Send("POST", path, 400, "board", new[] { Point(1, 0, null, 22) });
    await Send("POST", path, 200, "board", new[] { a });
    await Send("POST", "series/1/start", 200, op);
    await Send("POST", path, 200, "board", new[] { a });
    await Send("POST", path, 409, "board", new[] { b, Point(1, 0, 30, 22) });
    var curve = await Send("GET", "series/1/curve", 200, op);
    Check(curve["points"]!.AsArray().Count == 1, "atomic rollback");
    await Send("POST", path, 400, "board", new[] { Point(2, 5000, 23, 22), c });
    var ack = await Send("POST", path, 200, "board", new[] { c, b });
    Check(ack["accepted"]!.AsArray().Count == 2, "batch");
    var end = await Send("POST", "series/1/finish", 200, op);
    Check((string?)end["state"] == "completed", "completed");
    await Send("POST", path, 409, "board", new[] { Point(4, 6000, 26, 25) });
    await Send("POST", path, 200, "board", new[] { a });
    var protocol = await Send("GET", "series/1/protocol", 200, reviewer);
    Check(JsonNode.DeepEquals(protocol["points"], JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(
        new[] { a, b, c }))), "0, 2000, 4000 ms / A = 22, 23, 25 / B3 = 24 / C3 = 21");
    object Draft(int id) => new { sampleId = 1, seriesIds = new[] { id }, summary = "Контроль",
        conditions = "2 с", limitations = "Модель" };
    await Send("POST", "passports", 403, admin, Draft(1));
    await Send("POST", "passports", 201, op, Draft(1));
    var v = await Send("POST", "passports", 201, op, Draft(1));
    Check((int)v["passport"]!["version"]! == 2 && (string?)v["passport"]!["source"] == "simulated", "v2");
    await Send("GET", "passports/1", 200, reviewer);
    await Send("GET", "samples/1/passports", 200, op);
    await Send("POST", "series/2/start", 200, op);
    await Send("POST", "series/2/measurements", 200, "board", new[] { Point(1, 0, null, 0, 1), c });
    var stopped = await Send("POST", "series/2/finish", 200, op);
    Check((string?)stopped["state"] == "interrupted" && (int)stopped["missing"]![0]! == 2, "missing 2");
    await Send("POST", "series/2/measurements", 409, "board", new[] { b });
    await Send("POST", "passports", 409, op, Draft(2));
    var stats = await Send("GET", "series/1/statistics", 200, reviewer);
    var ch = stats["a"]!;
    var points = stats["cycles"]!;
    Check(Math.Abs((double)ch["mean"]! - 70.0 / 3) < 1e-10 &&
        (double)ch["min"]! == 22 && (double)ch["max"]! == 25 &&
        (double)ch["change"]! == 3, "A mean, min, max, change");
    Check((double)points[1]!["speedA"]! == 0.5 && (double)points[2]!["speedA"]! == 1 &&
        (double)points[2]!["d"]! == 1 && (double)points[2]!["h"]! == 4 &&
        (double)points[2]!["k"]! == 3, "speeds and D H K");
    var gaps = await Send("GET", "series/2/statistics", 200, op);
    Check((int)gaps["a"]!["missing"]! == 2 && gaps["cycles"]![0]!["d"] == null &&
        (double)gaps["cycles"]![0]!["k"]! == -21 && gaps["cycles"]![1]!["speedB"] == null,
        "no bridging, channel-specific nulls");
    async Task<JsonNode> Reference(int time, double? referenceC) =>
        await Send("POST", "series/1/reference", 200, op,
            new { seq = 3, elapsedMs = time, channel = "A", stable = true, referenceC });
    Check((double)(await Reference(4000, 24.75))["deviation"]! == .25 &&
        (await Reference(4000, null))["deviation"] == null &&
        (await Reference(4001, 24.75))["deviation"] == null, "reference conditions");

    var demo = new { demonstration = true };
    var note = new { remark = "Уточнити кріплення" };
    await Send("POST", "passports/1/return", 400, reviewer, new { remark = " " });
    Check((string?)(await Send("POST", "passports/1/return", 200, reviewer, note))["remark"]
        == note.remark, "review comment");
    await Send("POST", "passports/1/approve", 409, reviewer, demo);
    await Send("POST", "passports/2/approve", 403, admin, demo);
    await Send("POST", "passports/2/approve", 409, reviewer, new { demonstration = false });
    var approved = await Send("POST", "passports/2/approve", 200, reviewer, demo);
    Check((string?)approved["state"] == "demo_approved" && approved["approvedUtc"] != null &&
        (int)approved["authorId"]! != (int)approved["reviewerId"]! &&
        (double)approved["calculations"]!["results"]![0]!["last"]!["h"]! == 4, "snapshot");
    await Send("POST", "passports/2/return", 409, reviewer, note);
    await Send("POST", "passports/2/approve", 409, reviewer, demo);
    Check((int)(await Send("POST", "passports", 201, op, Draft(1)))["passport"]!["version"]! == 3 &&
        JsonNode.DeepEquals(approved, (await Send("GET", "passports/2", 200, op))["passport"]),
        "new version leaves approved data unchanged");

    async Task<int> NewRun(double last, int? impact = 0, string setup = "clip", int final = 4000)
    {
        var plan = new { sampleId = 1, deviceId = 1, source = "simulated", expectedCount = 3,
            method = "Модельний вплив", pointA = "Ліворуч", pointB = "Праворуч",
            contactOk = true, impactMs = impact, setup };
        int id = (int)(await Send("POST", "series", 201, op, plan))["id"]!;
        await Send("POST", $"series/{id}/start", 200, op);
        await Send("POST", $"series/{id}/measurements", 200, "board",
            new[] { a, b, Point(3, final, last, 24) });
        await Send("POST", $"series/{id}/finish", 200, op);
        return id;
    }
    await NewRun(24.5, 0, "");
    await NewRun(25.5, 500, "", 4500);
    await NewRun(27, null, "");
    await NewRun(24);
    var compare = await Send("GET", "series/compare?ids=1&ids=3&ids=4&offsetMs=4000", 200, op);
    Check((double)compare["spread"]! == 1 && (double)compare["rows"]![2]!["h"]! == 4.5,
        "aligned H 4 / 3.5 / 4.5");
    foreach (var (id, reason) in new[] { (5, "unknown_impact"), (6, "incompatible"),
        (4, "no_common_point"), (2, "interrupted") })
    {
        var r = await Send("GET", $"series/compare?ids=1&ids={id}&offsetMs=2000", 200, op);
        Check(r["spread"] == null && (string?)r["warning"] == reason, reason);
    }
    await Send("POST", "samples", 201, op, Sample("P-85", 2.5));
    await Send("POST", "series", 201, op, new { sampleId = 2, deviceId = 1,
        source = "simulated", expectedCount = 1, method = "Модель", pointA = "A",
        pointB = "B", contactOk = true });
    await Send("POST", "series/7/start", 200, op);
    async Task<int> Race(double value)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/series/7/measurements");
        req.Headers.Add("X-Device-Key", secrets["key"]);
        req.Content = JsonContent.Create(new[] { Point(1, 0, value, 0) });
        using var res = await client.SendAsync(req);
        return (int)res.StatusCode;
    }
    var codes = await Task.WhenAll(Race(-1), Race(-2));
    Check(codes.Order().SequenceEqual(new[] { 200, 409 }), "parallel writes 200 + 409");
    await Send("POST", "series/7/finish", 200, op);
    await Send("POST", "passports", 409, op, new { sampleId = 1, seriesIds = new[] { 1, 7 },
        summary = "Контроль", conditions = "2 с", limitations = "Модель" });
    await Send("POST", "series", 201, op, Plan("simulated"));
    await Send("POST", "series/8/start", 200, op);
    await Send("POST", "series/8/measurements", 400, "board",
        new[] { a, b, Point(3, 2000, 0, 0) });
    object Cold(int seq, int elapsedMs, double aC) =>
        new { seq, elapsedMs, aC, bC = (double?)null, cC = 0, qualityFlags = 2 };
    await Send("POST", "series/8/measurements", 200, "board",
        new[] { Cold(1, 0, -3), Cold(2, 1500, 0), Cold(3, 3500, 1) });
    await Send("POST", "series/8/finish", 200, op);
    var cold = await Send("GET", "series/8/statistics", 200, op);
    Check(cold["b"]!["mean"] == null && (double)cold["cycles"]![1]!["speedA"]! == 2 &&
        (double)cold["cycles"]![2]!["speedA"]! == .5 && (double)cold["a"]!["min"]! == -3,
        "negative, zero, irregular, empty channel");
    await Send("POST", "passports", 409, op, Draft(8));

    await Send("GET", "admin/users", 403, op);
    var users = await Send("GET", "admin/users", 200, admin);
    Check(!users.ToString().Contains("password", StringComparison.OrdinalIgnoreCase), "no password fields");
    object Access(string role, bool blocked) => new { role, blocked };
    await Send("PUT", "admin/users/3", 409, admin, Access("admin", true));
    await Send("PUT", "admin/users/3", 409, admin, Access("operator", false));
    secrets["second"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(20)) + "aZ7!";
    await Send("POST", "admin/users", 201, admin,
        new { login = "second", password = secrets["second"], role = "operator" });
    var second = await Login("second");
    await Send("GET", "series/1/protocol", 403, second);
    await Send("GET", "export?ids=1", 403, second);
    await Send("GET", "passports/1", 404, second);
    await Send("POST", "passports", 403, second, Draft(1));
    await Send("PUT", "admin/users/4", 200, admin, Access("reviewer", false));
    await Send("GET", "users/me", 401, second);
    second = await Login("second");
    await Send("GET", "series/1/protocol", 200, second);
    await Send("PUT", "admin/users/4", 200, admin, Access("reviewer", true));
    await Send("GET", "users/me", 401, second);
    await Send("POST", "auth/login", 401, null, new { login = "second", password = secrets["second"] });
    await Send("PUT", "admin/users/4", 200, admin, Access("operator", false));
    await Send("GET", "users/me", 401, second);
    await Send("GET", "users/me", 200, await Login("second"));
    var spare = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    await Send("POST", "admin/devices", 201, admin, new { serial = "SIM-02", source = "simulated", key = spare });
    object Sensor(string channel) => new { channel, address = "NEXT-" + channel };
    await Send("PUT", "admin/devices/2/sensors", 400, admin, new[] { Sensor("A"), Sensor("A"), Sensor("C") });
    await Send("PUT", "admin/devices/2/sensors", 204, admin, new[] { Sensor("A"), Sensor("B"), Sensor("C") });
    await Send("PUT", "admin/devices/2/state", 204, admin, new { enabled = true });
    await Send("PUT", "admin/devices/1/state", 204, admin, new { enabled = false });
    await Send("GET", "device/active", 401, "board");
    await Send("PUT", "admin/devices/1/state", 204, admin, new { enabled = true });
    var nextKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    await Send("PUT", "admin/devices/1/key", 204, admin, new { key = nextKey });
    await Send("GET", "device/active", 401, "board");
    secrets["key"] = nextKey;
    await Send("GET", "device/active", 404, "board");
    var defaults = await Send("GET", "admin/settings", 200, admin);
    await Send("PUT", "admin/settings", 400, admin, new { version = 1, intervalMs = 0 });
    await Send("PUT", "admin/settings", 200, admin, new { version = 1, intervalMs = 3000 });
    var planned = await Send("POST", "series", 201, op, Plan("simulated"));
    Check((int)planned["intervalMs"]! == 3000 &&
        (int)(await Send("GET", "series/1", 200, op))["intervalMs"]! == 2000, "historical interval");
    await Send("POST", "series/9/finish?abort=true", 200, op);
    await Send("PUT", "admin/settings", 200, admin, defaults);
    var bundle = await Send("GET", "export?ids=1&ids=3", 200, admin);
    var csv = await Send("GET", "export?ids=1&format=csv", 200, op);
    Check(csv.ToString().Contains("1,simulated,2,2000,23,22.5,21,0"), "CSV model");
    await Send("POST", "admin/import", 400, admin, bundle);
    bundle["series"]![0]!["id"] = 101;
    bundle["series"]![1]!["id"] = 102;
    var broken = bundle.DeepClone();
    broken["series"]![1]!["points"]![0]!["aC"] = 200;
    await Send("POST", "admin/import", 400, admin, broken);
    await Send("GET", "series/101", 404, reviewer);
    broken = bundle.DeepClone();
    broken["series"]![1]!["plan"]!["sampleId"] = 999;
    await Send("POST", "admin/import", 400, admin, broken);
    broken = bundle.DeepClone();
    broken["temperature"] = "F";
    await Send("POST", "admin/import", 400, admin, broken);
    Check((int)(await Send("POST", "admin/import", 200, admin, bundle))["imported"]! == 2, "JSON import");
    Check(JsonNode.DeepEquals((await Send("GET", "series/101/curve", 200, op))["points"],
        protocol["points"]), "imported readings");
    await Send("POST", "passports", 409, op, Draft(101));
    var events = await Send("GET", "admin/audit?limit=100", 200, admin);
    Check(!events.ToString().Contains(nextKey) && !events.ToString().Contains(secrets["second"]) &&
        !events.ToString().Contains(admin) && events.ToString().Contains("demo_approved"), "audit");
    Check((await Send("GET", "admin/audit?action=user.block&userId=3", 200, admin)).AsArray().Count == 1,
        "audit filter");
    await Send("POST", "samples/1/archive", 204, op);
    await Send("POST", "series", 409, op, Plan("simulated"));
    Stop();
    await Start();
    op = await Login("operator");
    Check(JsonNode.DeepEquals(protocol, await Send("GET", "series/1/protocol", 200, op)), "restart");
    var saved = (await Send("GET", "series/2/curve", 200, op))["points"]![0]!;
    Check(saved["aC"] == null && (double)saved["bC"]! == 0 && (int)saved["qualityFlags"]! == 1, "null / 0");
    Check(JsonNode.DeepEquals(approved, (await Send("GET", "passports/2", 200, op))["passport"]), "restart snapshot");
    Stop();
    var backup = Path.Combine(folder.FullName, "backup");
    var restored = Path.Combine(folder.FullName, "restored");
    await Maintain("backup", backup);
    await Start();
    admin = await Login("admin");
    await Send("PUT", "admin/settings", 200, admin, new { version = 1, intervalMs = 4500 });
    Stop();
    await Maintain("restore", backup, restored);
    var originalFile = dbFile;
    dbFile = Path.Combine(restored, "thermal.db");
    await Start();
    await Send("GET", "admin/users", 401, admin);
    op = await Login("operator");
    admin = await Login("admin");
    Check(JsonNode.DeepEquals(protocol, await Send("GET", "series/1/protocol", 200, op)), "restored protocol");
    Check(JsonNode.DeepEquals(defaults, await Send("GET", "admin/settings", 200, admin)), "restored settings");
    Check((await Send("GET", "admin/audit?action=restore", 200, admin)).AsArray().Count == 1, "restore event");
    Stop();
    dbFile = originalFile;
    await Start();
    admin = await Login("admin");
    Check((int)(await Send("GET", "admin/settings", 200, admin))["intervalMs"]! == 4500, "original database intact");
    Check((await Send("GET", "admin/audit?action=backup", 200, admin)).AsArray().Count == 1, "backup event");
    Contract.Finish();
    Console.WriteLine($"PASS {passed}");
}
finally
{
    Stop();
    folder.Delete(true);
}
