using ClinicBilling.Api.Data;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<ClinicBillingDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("ClinicBilling")));

var app = builder.Build();

app.MapGet("/api/health", () => TypedResults.Ok(new { status = "ok" }));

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
});

app.Run();

public partial class Program;
