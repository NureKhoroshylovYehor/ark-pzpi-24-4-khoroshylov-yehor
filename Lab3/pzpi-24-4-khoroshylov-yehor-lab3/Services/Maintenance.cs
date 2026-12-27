using Microsoft.Data.Sqlite;
using System.Text.Json;
using System.Security.Cryptography;

namespace Thermal;

public static class Maintenance
{
    private record Check(int Count, int? ControlId, string? ProtocolHash,
        int IntervalMs, string Schema, string Data);

    private static SqliteConnection Open(string path, bool create)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, ForeignKeys = true, Pooling = false,
            Mode = create ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite
        }.ToString());
        connection.Open();
        return connection;
    }

    private static LabDb Context(SqliteConnection c) =>
        new(new DbContextOptionsBuilder<LabDb>().UseSqlite(c).Options);

    private static string Digest(object value) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    private static Check Inspect(SqliteConnection c)
    {
        using var db = Context(c);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check";
        if ((string?)cmd.ExecuteScalar() != "ok") throw new InvalidDataException("integrity");
        cmd.CommandText = "PRAGMA foreign_key_check";
        if (cmd.ExecuteScalar() != null) throw new InvalidDataException("foreign keys");
        if (!db.Database.GetAppliedMigrations().SequenceEqual(db.Database.GetMigrations()))
            throw new InvalidDataException("migrations");
        cmd.CommandText = "SELECT sql FROM sqlite_master WHERE sql IS NOT NULL ORDER BY name";
        var schema = new List<string>();
        using (var reader = cmd.ExecuteReader())
            while (reader.Read()) schema.Add(reader.GetString(0));
        var control = db.Series.Where(x => x.EndUtc != null).OrderBy(x => x.Id).FirstOrDefault();
        var report = control == null ? null : new Recorder(db).Build(control).GetAwaiter().GetResult();
        if (report != null && report.Run.State == "completed" && report.Missing.Length > 0)
            throw new InvalidDataException("protocol");
        return new(db.Series.Count(), control?.Id, report == null ? null : Digest(report),
            Parameters.Interval(db).Result, Digest(schema),
            Digest(db.Settings.OrderBy(x => x.Name).ToList()));
    }

    public static void Run(string live, string[] args)
    {
        bool restore = args is ["maintenance", "restore", _, _];
        if (!restore && args is not ["maintenance", "backup", _])
            throw new ArgumentException("maintenance backup NEW_DIR | maintenance restore SOURCE NEW_DIR");
        string dest = Path.GetFullPath(args[^1]);
        if (Directory.Exists(dest) || File.Exists(dest)) throw new IOException("Choose a new directory");
        Directory.CreateDirectory(dest);
        string output = Path.Combine(dest, "thermal.db");
        string source = restore ? Path.Combine(args[2], "thermal.db") : live;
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
        Console.WriteLine($"OK {args[1]} series={actual.Count} control={actual.ControlId} interval={actual.IntervalMs}");
    }
}
