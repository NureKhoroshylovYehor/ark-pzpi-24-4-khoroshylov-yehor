using Microsoft.AspNetCore.Identity;
using System.Security.Cryptography;
using System.Text;

namespace Thermal;

public static class Demo
{
    public static string Hash(string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    public static async Task Initialize(IServiceProvider services)
    {
        var db = services.GetRequiredService<LabDb>();
        var config = services.GetRequiredService<IConfiguration>();
        if (config["LAB_DEMO"] != "1") return;
        var roles = services.GetRequiredService<RoleManager<Role>>();
        var users = services.GetRequiredService<UserManager<User>>();
        await using var tx = await db.Database.BeginTransactionAsync();
        foreach (var name in new[] { "operator", "reviewer", "admin" })
        {
            if (!await roles.RoleExistsAsync(name))
                Check(await roles.CreateAsync(new Role { Name = name }));
            if (await users.FindByNameAsync(name) != null) continue;
            var password = config["LAB_" + name.ToUpperInvariant()];
            if (string.IsNullOrWhiteSpace(password))
                throw new InvalidOperationException("Missing LAB_" + name.ToUpperInvariant());
            var user = new User { UserName = name };
            Check(await users.CreateAsync(user, password));
            Check(await users.AddToRoleAsync(user, name));
        }
        if (!await db.Devices.AnyAsync())
        {
            var key = config["LAB_KEY"];
            if (key == null || key.Length < 32) throw new InvalidOperationException("LAB_KEY too short");
            var board = new Device { Serial = "SIM-01", KeyHash = Hash(key), Enabled = true };
            db.Devices.Add(board);
            db.Materials.Add(new Material { Name = "Демонстраційна кераміка" });
            db.Settings.Add(new Setting { Name = "IntervalMs", Value = "2000" });
            await db.SaveChangesAsync();
            foreach (var channel in new[] { "A", "B", "C" })
                db.Sensors.Add(new Sensor
                {
                    DeviceId = board.Id, Channel = channel, Address = "SIM-" + channel
                });
            await db.SaveChangesAsync();
        }
        await tx.CommitAsync();
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(", ", result.Errors.Select(x => x.Code)));
    }
}
