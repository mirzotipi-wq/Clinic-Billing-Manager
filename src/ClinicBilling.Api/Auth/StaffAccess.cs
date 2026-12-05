using System.Security.Claims;
using System.Threading.RateLimiting;
using ClinicBilling.Api.Data;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ClinicBilling.Api.Auth;

internal static class StaffAccess
{
    public const string ReadPolicy = "staff-read";
    public const string WritePolicy = "staff-write";
    public const string LoginRatePolicy = "staff-login";
    public const string Receptionist = "receptionist";
    public const string Reviewer = "reviewer";

    public static IServiceCollection AddStaffAccess(this IServiceCollection services,
        IConfiguration configuration, IHostEnvironment environment)
    {
        var securePolicy = environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        services.AddScoped<PasswordHasher<StaffUser>>();
        services.AddScoped<StaffAuthenticationService>();
        services.AddSingleton<UnknownStaffPassword>();
        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-CSRF-TOKEN";
            options.Cookie.Name = "ClinicBilling.Antiforgery";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = securePolicy;
            options.Cookie.IsEssential = true;
        });
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = "ClinicBilling.Session";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.Cookie.SecurePolicy = securePolicy;
                options.Cookie.Path = "/";
                options.Cookie.IsEssential = true;
                options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
                options.SlidingExpiration = false;
                options.Events.OnRedirectToLogin = context =>
                    WriteErrorAsync(context.Response, 401, "authentication_required");
                options.Events.OnRedirectToAccessDenied = context =>
                    WriteErrorAsync(context.Response, 403, "access_denied");
                options.Events.OnValidatePrincipal = async context =>
                {
                    // Public probes do not depend on a caller's stale session or the staff table.
                    if (context.Request.Path.Equals("/api/health", StringComparison.OrdinalIgnoreCase)
                        || context.Request.Path.Equals("/api/ready", StringComparison.OrdinalIgnoreCase))
                        return;
                    if (!StaffDatabase.HasConnectionString(configuration.GetConnectionString("ClinicBilling")))
                        throw new StaffDatabaseUnavailableException();

                    var database = context.HttpContext.RequestServices.GetRequiredService<ClinicBillingDbContext>();
                    var id = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                    var staff = id is null ? null : await database.StaffUsers.AsNoTracking()
                        .SingleOrDefaultAsync(user => user.Id == id, context.HttpContext.RequestAborted);
                    if (staff is null || !staff.Enabled || !IsKnownRole(staff.Role)
                        || staff.Role != context.Principal?.FindFirstValue(ClaimTypes.Role))
                    {
                        context.RejectPrincipal();
                        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                        return;
                    }

                    // Names may change, but a role change must require a new sign-in.
                    context.ReplacePrincipal(CreatePrincipal(staff));
                };
            });
        services.AddAuthorization(options =>
        {
            options.AddPolicy(ReadPolicy, policy => policy.RequireAuthenticatedUser()
                .RequireRole(Receptionist, Reviewer));
            options.AddPolicy(WritePolicy, policy => policy.RequireAuthenticatedUser()
                .RequireRole(Receptionist));
        });
        services.AddRateLimiter(options =>
        {
            options.AddPolicy(LoginRatePolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "local",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 5,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));
            options.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "60";
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await context.HttpContext.Response.WriteAsJsonAsync(new { code = "too_many_attempts" }, cancellationToken);
            };
        });
        return services;
    }

    public static WebApplication UseStaffAccess(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
                context.Response.Headers.CacheControl = "no-store";
            try
            {
                await next(context);
            }
            catch (Exception error) when (!context.Response.HasStarted && StaffDatabase.IsUnavailable(error))
            {
                await WriteErrorAsync(context.Response, 503, "database_unavailable");
            }
        });
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.Use(async (context, next) =>
        {
            if (context.GetEndpoint()?.Metadata.GetMetadata<StaffAntiforgeryRequired>() is not null)
            {
                try
                {
                    await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
                }
                catch (AntiforgeryValidationException)
                {
                    await WriteErrorAsync(context.Response, 400, "invalid_csrf_token");
                    return;
                }
            }
            await next(context);
        });
        return app;
    }

    public static bool IsKnownRole(string role) => role is Receptionist or Reviewer;

    public static ClaimsPrincipal CreatePrincipal(StaffUser staff) => new(new ClaimsIdentity(
    [
        new Claim(ClaimTypes.NameIdentifier, staff.Id),
        new Claim(ClaimTypes.Name, staff.DisplayName),
        new Claim("username", staff.Username),
        new Claim(ClaimTypes.Role, staff.Role)
    ], CookieAuthenticationDefaults.AuthenticationScheme));

    private static async Task WriteErrorAsync(HttpResponse response, int status, string code)
    {
        response.StatusCode = status;
        await response.WriteAsJsonAsync(new { code });
    }
}
