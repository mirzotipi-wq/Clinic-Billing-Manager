using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using ClinicBilling.Api.Auth;
using ClinicBilling.Api.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ClinicBilling.Api.Tests;

// Real cookie/authentication endpoints run against fictional in-memory staff accounts.
// Monetary SQL locking, transactions, constraints and persistence are exercised by the live suite.
internal sealed class StaffTestApplication : WebApplicationFactory<Program>
{
    public const string ReceptionistPassword = "Fictional-receptionist-credentials";
    public const string ReviewerPassword = "Fictional-reviewer-credentials";
    private readonly string databaseName = Guid.NewGuid().ToString("N");
    public TestStaffClock Clock { get; } = new();
    public string EnvironmentName { get; init; } = "Development";
    public bool ExerciseUnconfiguredReadiness { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:ClinicBilling"] = "Server=staff-tests;Database=Fictional",
                ["Billing:MigrateOnStartup"] = "false",
                ["StaffBootstrap:Enabled"] = "false"
            }));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<ClinicBillingDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ClinicBillingDbContext>>();
            services.AddDbContext<ClinicBillingDbContext>((provider, options) =>
            {
                // Sign-in still uses fictional in-memory staff. Readiness must inspect the
                // real relational provider's empty configuration after the test removes it.
                if (ExerciseUnconfiguredReadiness && string.IsNullOrWhiteSpace(provider
                    .GetRequiredService<IConfiguration>().GetConnectionString("ClinicBilling")))
                    options.UseSqlServer("");
                else
                    options.UseInMemoryDatabase(databaseName);
            });
            services.Configure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme,
                options => options.TimeProvider = Clock);
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        using var scope = host.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ClinicBillingDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher<StaffUser>>();
        foreach (var (id, username, displayName, role, password) in new[]
        {
            ("staff-receptionist", "receptionist.demo", "Alex Receptionist", StaffAccess.Receptionist, ReceptionistPassword),
            ("staff-reviewer", "reviewer.demo", "Riley Reviewer", StaffAccess.Reviewer, ReviewerPassword)
        })
        {
            var staff = new StaffUser
            {
                Id = id, Username = username, NormalizedUsername = username.ToUpperInvariant(),
                DisplayName = displayName, Role = role, PasswordHash = "pending", Enabled = true
            };
            staff.PasswordHash = hasher.HashPassword(staff, password);
            database.StaffUsers.Add(staff);
        }
        database.SaveChanges();
        return host;
    }

    public HttpClient CreateStaffClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        BaseAddress = new Uri("https://localhost")
    });

    public async Task UpdateStaffAsync(string id, Action<StaffUser> change)
    {
        await using var scope = Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ClinicBillingDbContext>();
        var staff = await database.StaffUsers.SingleAsync(user => user.Id == id);
        change(staff);
        await database.SaveChangesAsync();
    }
}

internal sealed class TestStaffClock : TimeProvider
{
    private DateTimeOffset now = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(TimeSpan elapsed) => now += elapsed;
}

internal static class StaffTestRequests
{
    public static async Task RefreshCsrfAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/auth/csrf");
        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", body.RootElement.GetProperty("token").GetString());
    }

    public static async Task<HttpResponseMessage> SignInAsync(HttpClient client, string role = StaffAccess.Receptionist)
    {
        await RefreshCsrfAsync(client);
        var response = await client.PostAsJsonAsync("/api/auth/login", new
        {
            username = role == StaffAccess.Receptionist ? "receptionist.demo" : "reviewer.demo",
            password = role == StaffAccess.Receptionist
                ? StaffTestApplication.ReceptionistPassword : StaffTestApplication.ReviewerPassword
        });
        if (response.IsSuccessStatusCode) await RefreshCsrfAsync(client);
        return response;
    }

    // Only request-validation tests use this handler, independently of the production cookie scheme.
    public static WebApplicationFactory<Program> WithValidationStaff(this WebApplicationFactory<Program> factory) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddAuthentication("validation-staff")
                .AddScheme<AuthenticationSchemeOptions, ValidationStaffHandler>("validation-staff", _ => { })));
}

internal sealed class ValidationStaffHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, "validation-receptionist"),
            new Claim(ClaimTypes.Name, "Validation Receptionist"),
            new Claim("username", "validation.demo"),
            new Claim(ClaimTypes.Role, StaffAccess.Receptionist)
        ], Scheme.Name));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }
}
