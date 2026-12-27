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

async Task Start()
{
    var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
    start.ArgumentList.Add(Path.GetFullPath("bin/Debug/net10.0/Thermal.dll"));
    start.ArgumentList.Add("--urls");
    start.ArgumentList.Add(url);
    start.Environment["LAB_DB"] = Path.Combine(folder.FullName, "test.db");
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
    await Send("POST", "samples/1/archive", 204, op);
    await Send("POST", "series", 409, op, Plan("simulated"));
    Stop();
    await Start();
    op = await Login("operator");
    Check(JsonNode.DeepEquals(protocol, await Send("GET", "series/1/protocol", 200, op)), "restart");
    var saved = (await Send("GET", "series/2/curve", 200, op))["points"]![0]!;
    Check(saved["aC"] == null && (double)saved["bC"]! == 0 && (int)saved["qualityFlags"]! == 1, "null / 0");
    Console.WriteLine($"PASS {passed}");
}
finally
{
    Stop();
    folder.Delete(true);
}
