using Microsoft.AspNetCore.Identity;

namespace Thermal;

[ApiController, Route("api")]
public abstract class Api : ControllerBase
{
    protected int Actor => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    protected const string Staff = "operator,reviewer,admin";
    protected const string Readers = "operator,reviewer";
    protected ConflictObjectResult Clash(string code) => Conflict(Errors.Message(HttpContext, code));
}

public class SessionController(UserManager<User> users, SignInManager<User> login,
    Tickets tickets, LabDb db) : Api
{
    [HttpPost("auth/login")]
    public async Task<IActionResult> Login(LoginInput input)
    {
        var user = await users.FindByNameAsync(input.Login);
        var ok = user != null && !user.Blocked && (await login.CheckPasswordSignInAsync(user, input.Password, true)).Succeeded;
        db.Events.Add(new AuditEvent { UserId = user?.Id, Action = "login",
            Target = "session", Result = ok ? "ok" : "denied" });
        await db.SaveChangesAsync();
        if (!ok) return Unauthorized();
        return Ok(new { accessToken = tickets.Issue(user!), expiresIn = 1800 });
    }

    [Authorize(Roles = Staff), HttpGet("users/me")]
    public IActionResult Me() => Ok(new { id = Actor, role = User.FindFirstValue(ClaimTypes.Role) });
}
