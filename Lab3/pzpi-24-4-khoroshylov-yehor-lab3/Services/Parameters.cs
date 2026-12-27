namespace Thermal;

public static class Parameters
{
    public static async Task<int> Interval(LabDb db) =>
        int.Parse((await db.Settings.FindAsync("IntervalMs"))?.Value ?? "2000");

    public static async Task Log(this LabDb db, int? actor, string action, string target,
        string result = "ok")
    {
        db.Events.Add(new AuditEvent { UserId = actor, Action = action,
            Target = target, Result = result });
        await db.SaveChangesAsync();
    }
}
