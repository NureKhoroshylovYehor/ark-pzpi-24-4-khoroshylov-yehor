global using Microsoft.AspNetCore.Mvc;
global using Microsoft.AspNetCore.Authorization;
global using Microsoft.EntityFrameworkCore;
global using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Data.Sqlite;
using System.Text.Json.Serialization;
using Thermal;

var builder = WebApplication.CreateBuilder(args);
var connection = new SqliteConnectionStringBuilder
{
    DataSource = builder.Configuration["LAB_DB"] ?? "thermal.db",
    ForeignKeys = true
};
builder.Services.AddDbContext<LabDb>(o => o.UseSqlite(connection.ToString()));
builder.Services.AddIdentityCore<User>(o => o.Password.RequiredLength = 12)
    .AddRoles<Role>().AddEntityFrameworkStores<LabDb>().AddSignInManager();
builder.Services.AddDataProtection();
builder.Services.AddAuthentication("Lab").AddScheme<Microsoft.AspNetCore.Authentication
    .AuthenticationSchemeOptions, LabAuth>("Lab", null);
builder.Services.AddAuthorization();
builder.Services.AddScoped<Tickets>();
builder.Services.AddScoped<Recorder>();
builder.Services.AddControllers(o => o.Filters.Add<WriteTransaction>())
    .ConfigureApiBehaviorOptions(o =>
    {
        o.SuppressMapClientErrors = true;
        o.InvalidModelStateResponseFactory = c => new BadRequestObjectResult(Errors.Message(c.HttpContext, "invalid_input"));
    })
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.RespectRequiredConstructorParameters = true;
        o.JsonSerializerOptions.NumberHandling = JsonNumberHandling.Strict;
        o.JsonSerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    });

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<LabDb>();
    await db.Database.MigrateAsync();
    await Demo.Initialize(scope.ServiceProvider);
}

app.UseExceptionHandler(error => error.Run(async ctx =>
{
    ctx.Response.StatusCode = 500;
    await ctx.Response.WriteAsJsonAsync(Errors.Message(ctx,"server_error"));
}));
app.UseStatusCodePages(async page =>
{
    var response = page.HttpContext.Response;
    await response.WriteAsJsonAsync(Errors.Message(page.HttpContext, $"http_{response.StatusCode}"));
});
app.Use(async (ctx, next) =>
{
    if (!ctx.Request.IsHttps && ctx.Connection.RemoteIpAddress is { } ip
        && !System.Net.IPAddress.IsLoopback(ip))
    {
        ctx.Response.StatusCode = 403;
        return;
    }
    ctx.Response.Headers.CacheControl = "no-store";
    await next();
});
app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi.json", "Thermal v1"));
app.MapGet("/openapi.json", () => Results.File(
    Path.Combine(AppContext.BaseDirectory, "openapi.json"), "application/json"));
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();

// Перевірка стану та запис відбуваються в одній транзакції до відправлення відповіді.
public class WriteTransaction(LabDb db) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (HttpMethods.IsGet(request.Method) || request.Path.StartsWithSegments("/api/auth"))
        {
            await next();
            return;
        }
        await using var tx = await db.Database.BeginTransactionAsync();
        var outcome = await next();
        if (outcome.Exception is DbUpdateException { InnerException: SqliteException { SqliteErrorCode: 19 } })
        {
            outcome.ExceptionHandled = true;
            outcome.Result = new ConflictObjectResult(Errors.Message(context.HttpContext,"constraint"));
        }
        else if (outcome.Exception == null &&
            outcome.Result is not Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult { StatusCode: >= 400 })
            await tx.CommitAsync();
    }
}
