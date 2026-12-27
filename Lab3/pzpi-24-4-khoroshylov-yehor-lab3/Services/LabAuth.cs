using System.Security.Cryptography;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Thermal;

public class Tickets(IDataProtectionProvider provider)
{
    private readonly ITimeLimitedDataProtector protector =
        provider.CreateProtector("Thermal.User.v1").ToTimeLimitedDataProtector();

    public string Issue(User user) =>
        protector.Protect($"{user.Id}:{user.SecurityStamp}", TimeSpan.FromMinutes(30));

    public async Task<User?> Read(string token, UserManager<User> users)
    {
        try
        {
            var data = protector.Unprotect(token).Split(':');
            var user = await users.FindByIdAsync(data[0]);
            if (user == null || user.Blocked || user.SecurityStamp != data[1] || await users.IsLockedOutAsync(user))
                return null;
            return user;
        }
        catch (CryptographicException) { return null; }
        catch (FormatException) { return null; }
    }
}

public class LabAuth(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder, LabDb db, UserManager<User> users, Tickets tickets)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string header = Request.Headers.Authorization.ToString();
        string key = Request.Headers["X-Device-Key"].ToString();
        if (key.Length > 0 && header.Length == 0)
        {
            var hash = Demo.Hash(key);
            var device = await db.Devices.SingleOrDefaultAsync(x => x.Enabled && x.KeyHash == hash);
            if (device != null) return Accept(device.Id, "device");
        }
        if (key.Length == 0 && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var user = await tickets.Read(header[7..], users);
            if (user != null && await users.GetRolesAsync(user) is [var role]
                && role is "operator" or "reviewer" or "admin")
                return Accept(user.Id, role);
        }
        return AuthenticateResult.NoResult();
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        return base.HandleChallengeAsync(properties);
    }

    private AuthenticateResult Accept(int id, string role)
    {
        var identity = new ClaimsIdentity(new[] {
            new Claim(ClaimTypes.NameIdentifier, id.ToString()),
            new Claim(ClaimTypes.Role, role)
        }, Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}
