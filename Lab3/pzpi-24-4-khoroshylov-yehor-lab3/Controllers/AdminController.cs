using Microsoft.AspNetCore.Identity;

namespace Thermal;

[Authorize(Roles = "admin")]
public class AdminController(LabDb db, UserManager<User> users) : Api
{
    private IActionResult Invalid(string code = "invalid_input") =>
        BadRequest(Errors.Message(HttpContext, code));

    private async Task<object> Status(User u) =>
        new { u.Id, login = u.UserName, role = (await users.GetRolesAsync(u)).Single(),
            u.Blocked, locked = await users.IsLockedOutAsync(u) };

    [HttpGet("admin/users")]
    public async Task<IActionResult> Users()
    {
        var rows = new List<object>();
        foreach (var u in await db.Users.OrderBy(x => x.Id).ToListAsync())
            rows.Add(await Status(u));
        return Ok(rows);
    }

    [HttpPost("admin/users")]
    public async Task<IActionResult> Create(NewUser input)
    {
        if (await users.FindByNameAsync(input.Login) != null) return Clash("duplicate_code");
        var u = new User { UserName = input.Login };
        if (!(await users.CreateAsync(u, input.Password)).Succeeded) return Invalid("credentials");
        if (!(await users.AddToRoleAsync(u, input.Role)).Succeeded) return Invalid();
        await db.Log(Actor, "user.create", $"user/{u.Id}/{input.Role}");
        return StatusCode(201, await Status(u));
    }

    [HttpPut("admin/users/{id:int}")]
    public async Task<IActionResult> Update(int id, Access input)
    {
        var u = await db.Users.FindAsync(id);
        if (u == null) return NotFound();
        string role = (await users.GetRolesAsync(u)).Single();
        if (role == "admin" && (input.Blocked || input.Role != "admin"))
        {
            var admins = await users.GetUsersInRoleAsync("admin");
            bool other = false;
            foreach (var a in admins)
                if (a.Id != id && !a.Blocked && !await users.IsLockedOutAsync(a))
                    other = true;
            if (!other) return Clash("last_admin");
        }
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
    }

    [HttpPost("admin/devices")]
    public async Task<IActionResult> Register(NewDevice input)
    {
        var d = new Device { Serial = input.Serial, KeyHash = Demo.Hash(input.Key),
            Source = input.Source, Enabled = false };
        db.Devices.Add(d);
        await db.SaveChangesAsync();
        await db.Log(Actor, "device.create", $"device/{d.Id}");
        return StatusCode(201, new { d.Id, d.Serial, d.Enabled, d.Source });
    }

    [HttpPut("admin/devices/{id:int}/state")]
    public async Task<IActionResult> Enable(int id, Switch input)
    {
        var d = await db.Devices.FindAsync(id);
        if (d == null) return NotFound();
        if (input.Enabled && await db.Sensors.CountAsync(x => x.DeviceId == id) != 3)
            return Clash("not_ready");
        d.Enabled = input.Enabled;
        await db.Log(Actor, d.Enabled ? "device.enable" : "device.disable", $"device/{id}");
        return NoContent();
    }

    [HttpPut("admin/devices/{id:int}/key")]
    public async Task<IActionResult> Replace(int id, KeyChange input)
    {
        var d = await db.Devices.FindAsync(id);
        if (d == null) return NotFound();
        string next = Demo.Hash(input.Key);
        if (next == d.KeyHash) return Invalid("same_key");
        d.KeyHash = next;
        await db.Log(Actor, "device.key", $"device/{id}");
        return NoContent();
    }

    [HttpPut("admin/devices/{id:int}/sensors")]
    public async Task<IActionResult> Assign(int id, [FromBody] Assignment[] inputs)
    {
        if (!await db.Devices.AnyAsync(x => x.Id == id)) return NotFound();
        if (inputs.Length != 3 || inputs.Any(x => x == null) ||
            inputs.Select(x => x.Channel).Distinct().Count() != 3 ||
            inputs.Select(x => x.Address.ToUpperInvariant()).Distinct().Count() != 3)
            return Invalid("channels");
        if (await db.Series.AnyAsync(x => x.DeviceId == id &&
            (x.State == "prepared" || x.State == "recording"))) return Clash("wrong_state");
        await db.Sensors.Where(x => x.DeviceId == id).ExecuteDeleteAsync();
        foreach (var x in inputs)
            db.Sensors.Add(new Sensor { DeviceId = id, Channel = x.Channel,
                Address = x.Address.ToUpperInvariant() });
        await db.Log(Actor, "device.assign", $"device/{id}");
        return NoContent();
    }

    [HttpGet("admin/settings")]
    public async Task<IActionResult> Settings() => Ok(new OptionsInput(1, await Parameters.Interval(db)));

    [HttpPut("admin/settings")]
    public async Task<IActionResult> Settings(OptionsInput input)
    {
        var setting = await db.Settings.FindAsync("IntervalMs");
        if (setting == null) db.Settings.Add(setting = new Setting { Name = "IntervalMs" });
        setting.Value = input.IntervalMs.ToString();
        await db.Log(Actor, "settings.update", setting.Name);
        return Ok(input);
    }

    [HttpGet("admin/audit")]
    public async Task<IActionResult> Log([FromQuery] string? action,
        [FromQuery] int? userId, [FromQuery] int limit = 100)
    {
        if (limit is < 1 or > 500) return Invalid();
        var q = db.Events.AsNoTracking();
        if (action != null) q = q.Where(x => x.Action == action);
        if (userId != null) q = q.Where(x => x.UserId == userId);
        return Ok(await q.OrderByDescending(x => x.Id).Take(limit).ToListAsync());
    }
}
