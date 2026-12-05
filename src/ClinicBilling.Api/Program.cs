using ClinicBilling.Api.Billing;
using ClinicBilling.Api.Data;
using ClinicBilling.Api.Auth;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
// The default request-start and request-finish logs include payment references in match URLs.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.Services.AddDbContext<ClinicBillingDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("ClinicBilling")));

builder.Services.AddScoped<PaymentService>();
builder.Services.AddStaffAccess(builder.Configuration, builder.Environment);
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

var app = builder.Build();

if (app.Configuration.GetValue<bool>("Billing:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var database = scope.ServiceProvider.GetRequiredService<ClinicBillingDbContext>();
    await database.Database.MigrateAsync();
}

await app.BootstrapStaffAsync();
app.UseStaffAccess();

app.UseStatusCodePages(async context =>
{
    var response = context.HttpContext.Response;
    if (response.StatusCode is 400 or 413 or 415)
        await response.WriteAsJsonAsync(new { code = "invalid_request" });
});

app.MapStaffEndpoints();
app.MapPaymentEndpoints();

app.MapGet("/api/health", () => TypedResults.Ok(new { status = "ok" }))
    .WithMetadata(new PublicServiceProbe());

app.MapGet("/api/ready", async (ClinicBillingDbContext database, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(database.Database.GetConnectionString()))
    {
        return Results.Json(new { status = "unconfigured" }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    if (await database.Database.CanConnectAsync(cancellationToken))
    {
        return Results.Ok(new { status = "ready" });
    }

    return Results.Json(new { status = "unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
}).WithMetadata(new PublicServiceProbe());

app.Run();

public partial class Program;
