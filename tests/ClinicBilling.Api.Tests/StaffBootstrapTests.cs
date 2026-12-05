using ClinicBilling.Api.Auth;
using ClinicBilling.Api.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ClinicBilling.Api.Tests;

public sealed class StaffBootstrapTests
{
    private const string ReceptionistPassword = "Bootstrap-fictional-receptionist";
    private const string ReviewerPassword = "Bootstrap-fictional-reviewer";

    [Fact]
    public async Task BootstrapCreatesHashedAccountsAndLaterStartupPreservesExistingAccountChanges()
    {
        await using var app = CreateApplication();
        await app.BootstrapStaffAsync();
        string changedPasswordHash;
        string originalReviewerHash;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<ClinicBillingDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher<StaffUser>>();
            Assert.Equal(2, await database.StaffUsers.CountAsync());
            var receptionist = await database.StaffUsers.SingleAsync(staff => staff.Id == "staff-receptionist");
            var reviewer = await database.StaffUsers.SingleAsync(staff => staff.Id == "staff-reviewer");
            Assert.Equal("receptionist.demo", receptionist.Username);
            Assert.Equal("RECEPTIONIST.DEMO", receptionist.NormalizedUsername);
            Assert.Equal(StaffAccess.Receptionist, receptionist.Role);
            Assert.Equal(StaffAccess.Reviewer, reviewer.Role);
            Assert.Equal("Alex Receptionist", receptionist.DisplayName);
            Assert.Equal("Riley Reviewer", reviewer.DisplayName);
            Assert.NotEqual(ReceptionistPassword, receptionist.PasswordHash);
            Assert.NotEqual(ReviewerPassword, reviewer.PasswordHash);
            Assert.Equal(PasswordVerificationResult.Success,
                hasher.VerifyHashedPassword(receptionist, receptionist.PasswordHash, ReceptionistPassword));
            Assert.Equal(PasswordVerificationResult.Success,
                hasher.VerifyHashedPassword(reviewer, reviewer.PasswordHash, ReviewerPassword));

            changedPasswordHash = hasher.HashPassword(receptionist, "A separately changed fictional password");
            originalReviewerHash = reviewer.PasswordHash;
            receptionist.PasswordHash = changedPasswordHash;
            receptionist.DisplayName = "Updated fictional staff";
            receptionist.Role = StaffAccess.Reviewer;
            receptionist.Enabled = false;
            await database.SaveChangesAsync();
        }

        app.Configuration["StaffBootstrap:ReceptionistPassword"] = "New environment value must not reset accounts";
        app.Configuration["StaffBootstrap:ReviewerPassword"] = "Another new environment value must not reset accounts";
        await app.BootstrapStaffAsync();
        await using var verification = app.Services.CreateAsyncScope();
        var stored = verification.ServiceProvider.GetRequiredService<ClinicBillingDbContext>();
        Assert.Equal(2, await stored.StaffUsers.CountAsync());
        var preserved = await stored.StaffUsers.SingleAsync(staff => staff.Id == "staff-receptionist");
        Assert.Equal(changedPasswordHash, preserved.PasswordHash);
        Assert.Equal("Updated fictional staff", preserved.DisplayName);
        Assert.Equal(StaffAccess.Reviewer, preserved.Role);
        Assert.False(preserved.Enabled);
        Assert.Equal(originalReviewerHash,
            (await stored.StaffUsers.SingleAsync(staff => staff.Id == "staff-reviewer")).PasswordHash);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task ExplicitBootstrapOutsideDevelopmentFailsWithoutCreatingAccounts(string environment)
    {
        await using var app = CreateApplication(environment: environment);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => app.BootstrapStaffAsync());
        Assert.Contains("only in Development", error.Message);
        Assert.DoesNotContain(ReceptionistPassword, error.Message);
        await AssertAccountCountAsync(app, 0);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task BootstrapRequiresExplicitOptIn(string environment)
    {
        await using var app = CreateApplication(environment: environment, enabled: false,
            receptionistPassword: null, reviewerPassword: null);
        await app.BootstrapStaffAsync();
        await AssertAccountCountAsync(app, 0);
    }

    [Theory]
    [InlineData(null, ReviewerPassword)]
    [InlineData(ReceptionistPassword, null)]
    [InlineData("short", ReviewerPassword)]
    [InlineData(ReceptionistPassword, "short")]
    [InlineData(ReceptionistPassword, ReceptionistPassword)]
    public async Task InvalidSecretConfigurationFailsBeforeCreatingEitherAccount(string? receptionistPassword,
        string? reviewerPassword)
    {
        await using var app = CreateApplication(receptionistPassword: receptionistPassword,
            reviewerPassword: reviewerPassword);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => app.BootstrapStaffAsync());
        Assert.Contains("two different", error.Message);
        await AssertAccountCountAsync(app, 0);
    }

    [Fact]
    public async Task ConflictingSecondIdentityDoesNotLeaveFirstAccountPartiallyProvisioned()
    {
        await using var app = CreateApplication();
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<ClinicBillingDbContext>();
            database.StaffUsers.Add(new StaffUser
            {
                Id = "existing-reviewer", Username = "reviewer.demo", NormalizedUsername = "REVIEWER.DEMO",
                DisplayName = "Existing fictional staff", Role = StaffAccess.Reviewer,
                PasswordHash = "existing-hash-must-not-be-replaced", Enabled = false
            });
            await database.SaveChangesAsync();
        }
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => app.BootstrapStaffAsync());
        Assert.Contains("conflicts", error.Message);
        await using var verification = app.Services.CreateAsyncScope();
        var stored = verification.ServiceProvider.GetRequiredService<ClinicBillingDbContext>();
        var existing = Assert.Single(await stored.StaffUsers.AsNoTracking().ToListAsync());
        Assert.Equal("existing-reviewer", existing.Id);
        Assert.Equal("existing-hash-must-not-be-replaced", existing.PasswordHash);
        Assert.False(existing.Enabled);
    }

    private static WebApplication CreateApplication(string environment = "Development", bool enabled = true,
        string? receptionistPassword = ReceptionistPassword, string? reviewerPassword = ReviewerPassword)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["StaffBootstrap:Enabled"] = enabled.ToString(),
            ["StaffBootstrap:ReceptionistPassword"] = receptionistPassword,
            ["StaffBootstrap:ReviewerPassword"] = reviewerPassword
        });
        var databaseName = Guid.NewGuid().ToString("N");
        builder.Services.AddDbContext<ClinicBillingDbContext>(options => options.UseInMemoryDatabase(databaseName));
        builder.Services.AddScoped<PasswordHasher<StaffUser>>();
        return builder.Build();
    }

    private static async Task AssertAccountCountAsync(WebApplication app, int count)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ClinicBillingDbContext>();
        Assert.Equal(count, await database.StaffUsers.CountAsync());
    }
}
