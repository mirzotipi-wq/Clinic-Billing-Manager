using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

namespace ClinicBilling.Api.Auth;

internal sealed record LoginRequest(string? Username, string? Password);
internal sealed record StaffView(string Id, string Username, string DisplayName, string Role);

internal sealed record StaffAntiforgeryRequired;

internal static class StaffEndpoints
{
    public static RouteHandlerBuilder RequireStaffAntiforgery(this RouteHandlerBuilder endpoint) =>
        endpoint.WithMetadata(new StaffAntiforgeryRequired());

    public static void MapStaffEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/auth");
        api.MapGet("/csrf", (HttpContext context, IAntiforgery antiforgery) =>
            Results.Ok(new { token = antiforgery.GetAndStoreTokens(context).RequestToken }));

        api.MapPost("/login", async (LoginRequest request, HttpContext context,
            StaffAuthenticationService authentication, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Username) || request.Username.Trim().Length > 64
                || request.Password is not { Length: > 0 and <= 1024 })
                return Results.BadRequest(new { code = "invalid_request" });
            if (!StaffDatabase.HasConnectionString(app.Configuration.GetConnectionString("ClinicBilling")))
                return Results.Json(new { code = "database_unavailable" }, statusCode: 503);

            var staff = await authentication.AuthenticateAsync(request.Username, request.Password, ct);
            if (staff is null)
                return Results.Json(new { code = "invalid_credentials" }, statusCode: 401);
            await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
                StaffAccess.CreatePrincipal(staff), new AuthenticationProperties
                {
                    IsPersistent = false,
                    AllowRefresh = false
                });
            return Results.Ok(new { staff = new StaffView(staff.Id, staff.Username, staff.DisplayName, staff.Role) });
        }).RequireStaffAntiforgery()
            .RequireRateLimiting(StaffAccess.LoginRatePolicy)
            .WithMetadata(new RequestSizeLimitAttribute(16 * 1024));

        api.MapGet("/session", (ClaimsPrincipal user) => Results.Ok(new
        {
            staff = new StaffView(user.FindFirstValue(ClaimTypes.NameIdentifier)!,
                user.FindFirstValue("username")!, user.FindFirstValue(ClaimTypes.Name)!,
                user.FindFirstValue(ClaimTypes.Role)!)
        })).RequireAuthorization(StaffAccess.ReadPolicy);

        api.MapPost("/logout", async (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        }).RequireAuthorization(StaffAccess.ReadPolicy).RequireStaffAntiforgery();
    }
}
