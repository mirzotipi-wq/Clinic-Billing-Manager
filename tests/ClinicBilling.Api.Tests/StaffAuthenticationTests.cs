using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ClinicBilling.Api.Auth;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ClinicBilling.Api.Tests;

public sealed class StaffAuthenticationTests
{
    [Fact]
    public async Task RealCookieSignInReturnsOnlyStaffIdentityAndSignOutRemovesAccess()
    {
        await using var application = new StaffTestApplication();
        using var client = application.CreateStaffClient();
        await AssertError(await client.GetAsync("/api/auth/session"), HttpStatusCode.Unauthorized, "authentication_required");

        using var login = await StaffTestRequests.SignInAsync(client);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var sessionCookie = Assert.Single(login.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("ClinicBilling.Session="));
        Assert.Contains("httponly", sessionCookie.ToLowerInvariant());
        Assert.Contains("samesite=strict", sessionCookie.ToLowerInvariant());
        Assert.DoesNotContain("expires=", sessionCookie.ToLowerInvariant());
        using var body = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        var staff = body.RootElement.GetProperty("staff");
        Assert.Equal(4, staff.EnumerateObject().Count());
        Assert.Equal("staff-receptionist", staff.GetProperty("id").GetString());
        Assert.Equal("Alex Receptionist", staff.GetProperty("displayName").GetString());

        using var session = await client.GetAsync("/api/auth/session");
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        Assert.True(session.Headers.CacheControl?.NoStore);
        using var logout = await client.PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        await AssertError(await client.GetAsync("/api/auth/session"), HttpStatusCode.Unauthorized, "authentication_required");
    }

    [Fact]
    public async Task AnonymousAndReviewerWritesAreRejectedBeforeBodyOrCsrfValidation()
    {
        await using var application = new StaffTestApplication();
        using var client = application.CreateStaffClient();
        foreach (var path in new[] { "/api/invoices", "/api/payments", "/api/payments/PAY/audit" })
            await AssertError(await client.GetAsync(path), HttpStatusCode.Unauthorized, "authentication_required");
        await AssertError(await client.PostAsync("/api/payments/import", new StringContent("{", Encoding.UTF8, "application/json")),
            HttpStatusCode.Unauthorized, "authentication_required");

        using var login = await StaffTestRequests.SignInAsync(client, StaffAccess.Reviewer);
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        foreach (var path in new[] { "/api/payments/import", "/api/payments/PAY/match" })
            await AssertError(await client.PostAsync(path, new StringContent("{", Encoding.UTF8, "application/json")),
                HttpStatusCode.Forbidden, "access_denied");
        using var invoices = await client.GetAsync("/api/invoices");
        using var payments = await client.GetAsync("/api/payments");
        Assert.Equal(HttpStatusCode.OK, invoices.StatusCode);
        Assert.Equal(HttpStatusCode.OK, payments.StatusCode);
        Assert.Equal("[]", await payments.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task LoginAndPermittedWritesRequireIdentityBoundCsrfTokens()
    {
        await using var application = new StaffTestApplication();
        using var client = application.CreateStaffClient();
        await AssertError(await client.PostAsJsonAsync("/api/auth/login", new
        {
            username = "receptionist.demo", password = StaffTestApplication.ReceptionistPassword
        }), HttpStatusCode.BadRequest, "invalid_csrf_token");
        await StaffTestRequests.RefreshCsrfAsync(client);
        var anonymousToken = client.DefaultRequestHeaders.GetValues("X-CSRF-TOKEN").Single();
        using var login = await StaffTestRequests.SignInAsync(client);
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", anonymousToken);
        await AssertError(await client.PostAsync("/api/auth/logout", null), HttpStatusCode.BadRequest, "invalid_csrf_token");
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        foreach (var path in new[] { "/api/payments/import", "/api/payments/PAY/match" })
            await AssertError(await client.PostAsync(path, new StringContent("{", Encoding.UTF8, "application/json")),
                HttpStatusCode.BadRequest, "invalid_csrf_token");
        using var payments = await client.GetAsync("/api/payments");
        Assert.Equal("[]", await payments.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UnknownDisabledAndWrongPasswordHaveTheSameFailure()
    {
        await using var application = new StaffTestApplication();
        using var client = application.CreateStaffClient();
        await application.UpdateStaffAsync("staff-reviewer", staff => staff.Enabled = false);
        await StaffTestRequests.RefreshCsrfAsync(client);
        foreach (var (username, password) in new[]
        {
            ("unknown.demo", "Incorrect fictional password"),
            ("receptionist.demo", "Incorrect fictional password"),
            ("reviewer.demo", StaffTestApplication.ReviewerPassword)
        })
            await AssertError(await client.PostAsJsonAsync("/api/auth/login", new { username, password }),
                HttpStatusCode.Unauthorized, "invalid_credentials");
        await AssertError(await client.GetAsync("/api/auth/session"), HttpStatusCode.Unauthorized, "authentication_required");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DisabledOrRoleChangedAccountCannotKeepItsOldSession(bool disable)
    {
        await using var application = new StaffTestApplication();
        using var client = application.CreateStaffClient();
        using var login = await StaffTestRequests.SignInAsync(client);
        login.EnsureSuccessStatusCode();
        await application.UpdateStaffAsync("staff-receptionist", staff =>
        {
            if (disable) staff.Enabled = false;
            else staff.Role = StaffAccess.Reviewer;
        });
        await AssertError(await client.PostAsync("/api/payments/import", null),
            HttpStatusCode.Unauthorized, "authentication_required");
    }

    [Fact]
    public async Task SessionExpiresAtThirtyMinutesWithoutSlidingRenewal()
    {
        await using var application = new StaffTestApplication();
        using var client = application.CreateStaffClient();
        using var login = await StaffTestRequests.SignInAsync(client);
        login.EnsureSuccessStatusCode();
        application.Clock.Advance(TimeSpan.FromMinutes(20));
        using var active = await client.GetAsync("/api/auth/session");
        Assert.Equal(HttpStatusCode.OK, active.StatusCode);
        application.Clock.Advance(TimeSpan.FromMinutes(11));
        await AssertError(await client.GetAsync("/api/auth/session"), HttpStatusCode.Unauthorized, "authentication_required");
    }

    [Fact]
    public async Task LoginAttemptsAreBoundedAndDoNotLeakAccountDetails()
    {
        await using var application = new StaffTestApplication();
        using var client = application.CreateStaffClient();
        await StaffTestRequests.RefreshCsrfAsync(client);
        for (var attempt = 0; attempt < 5; attempt++)
            await AssertError(await client.PostAsJsonAsync("/api/auth/login", new
            {
                username = "missing.demo", password = "Incorrect fictional password"
            }), HttpStatusCode.Unauthorized, "invalid_credentials");
        using var throttled = await client.PostAsJsonAsync("/api/auth/login", new
        {
            username = "receptionist.demo", password = StaffTestApplication.ReceptionistPassword
        });
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
        Assert.NotNull(throttled.Headers.RetryAfter);
        Assert.Contains("too_many_attempts", await throttled.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ProductionSessionCookieRequiresSecureTransport()
    {
        await using var application = new StaffTestApplication { EnvironmentName = "Production" };
        using var client = application.CreateStaffClient();
        using var login = await StaffTestRequests.SignInAsync(client);
        login.EnsureSuccessStatusCode();
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("ClinicBilling.Session="));
        Assert.Contains("secure", cookie.ToLowerInvariant());
    }

    [Theory]
    [InlineData("/api/health", HttpStatusCode.OK, "ok")]
    [InlineData("/api/health/", HttpStatusCode.OK, "ok")]
    [InlineData("/API/HEALTH", HttpStatusCode.OK, "ok")]
    [InlineData("/API/HEALTH/", HttpStatusCode.OK, "ok")]
    [InlineData("/api/ready", HttpStatusCode.ServiceUnavailable, "unconfigured")]
    [InlineData("/api/ready/", HttpStatusCode.ServiceUnavailable, "unconfigured")]
    [InlineData("/API/READY", HttpStatusCode.ServiceUnavailable, "unconfigured")]
    [InlineData("/API/READY/", HttpStatusCode.ServiceUnavailable, "unconfigured")]
    public async Task PublicProbesPreserveTheirOwnStatusWhenStaffDatabaseBecomesUnconfigured(
        string path, HttpStatusCode expectedCode, string expectedStatus)
    {
        await using var application = new StaffTestApplication { ExerciseUnconfiguredReadiness = true };
        using var client = application.CreateStaffClient();
        using var login = await StaffTestRequests.SignInAsync(client);
        login.EnsureSuccessStatusCode();
        application.Services.GetRequiredService<IConfiguration>()["ConnectionStrings:ClinicBilling"] = "";
        using var probe = await client.GetAsync(path);
        Assert.Equal(expectedCode, probe.StatusCode);
        Assert.Null(probe.Headers.Location);
        Assert.True(probe.Headers.CacheControl?.NoStore);
        using var payload = JsonDocument.Parse(await probe.Content.ReadAsStringAsync());
        var field = Assert.Single(payload.RootElement.EnumerateObject());
        Assert.Equal("status", field.Name);
        Assert.Equal(expectedStatus, field.Value.GetString());

        // A public probe must not bypass the current-account check for subsequent
        // session or billing requests, including their accepted URL variants.
        foreach (var protectedPath in new[] { "/api/auth/session", "/api/auth/session/", "/API/PAYMENTS/" })
            await AssertError(await client.GetAsync(protectedPath),
                HttpStatusCode.ServiceUnavailable, "database_unavailable");
    }

    private static async Task AssertError(HttpResponseMessage response, HttpStatusCode expected, string code)
    {
        using (response)
        {
            Assert.Equal(expected, response.StatusCode);
            Assert.Null(response.Headers.Location);
            Assert.True(response.Headers.CacheControl?.NoStore);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(code, Assert.Single(body.RootElement.EnumerateObject()).Value.GetString());
        }
    }
}
