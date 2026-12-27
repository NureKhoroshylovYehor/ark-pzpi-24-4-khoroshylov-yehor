using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

internal static class Contract
{
    private static readonly JsonNode Spec = JsonNode.Parse(File.ReadAllText("openapi.json"))!;
    private static readonly HashSet<string> Success = new();
    private static int responses;

    public static void Response(string method, string path, int status, string? media, string body)
    {
        var route = "/api/" + Regex.Replace(path.Split('?')[0], @"(?<=/)\d+(?=/|$)", "{id}");
        var operation = Spec["paths"]![route]![method.ToLowerInvariant()]!;
        var entry = operation["responses"]![status.ToString()]
            ?? throw new Exception($"Undocumented status {route} {status}");
        if (status is >= 200 and < 300) Success.Add(method + " " + route);
        if (status == 204)
        {
            if (body != "") throw new Exception("Unexpected content");
        }
        else
        {
            var schema = entry["content"]![media!]!["schema"]!;
            Validate(schema, media == "text/csv" ? JsonValue.Create(body) : JsonNode.Parse(body), route);
        }
        responses++;
    }

    private static void Validate(JsonNode schema, JsonNode? value, string path)
    {
        if (schema["$ref"] is { } link)
            schema = Spec["components"]!["schemas"]![link.ToString().Split('/').Last()]!;
        if (value == null)
        {
            if ((bool?)schema["nullable"] != true) throw new Exception("Unexpected null " + path);
            return;
        }
        if (schema["enum"] is JsonArray allowed && !allowed.Any(x => JsonNode.DeepEquals(x, value)))
            throw new Exception("Invalid enum " + path);
        switch ((string?)schema["type"])
        {
            case "array":
                foreach (var item in value.AsArray()) Validate(schema["items"]!, item, path + "[]");
                break;
            case "object":
                var obj = value.AsObject();
                if (schema["required"] is JsonArray required)
                    foreach (var key in required)
                        if (!obj.ContainsKey(key!.ToString())) throw new Exception($"Missing {path}.{key}");
                foreach (var pair in obj)
                {
                    var rule = schema["properties"]![pair.Key] ?? throw new Exception($"Extra {path}.{pair.Key}");
                    Validate(rule, pair.Value, path + "." + pair.Key);
                }
                break;
            case "integer": _ = value.GetValue<int>(); break;
            case "number": _ = value.GetValue<double>(); break;
            case "string": _ = value.GetValue<string>(); break;
            case "boolean": _ = value.GetValue<bool>(); break;
            default: throw new Exception(path);
        }
    }

    public static void Finish()
    {
        var total = Spec["paths"]!.AsObject().Sum(x => x.Value!.AsObject().Count);
        if (Success.Count != total) throw new Exception($"Routes {Success.Count}/{total}");
        Console.WriteLine($"OpenAPI responses={responses} successful operations={total}");
    }
}
