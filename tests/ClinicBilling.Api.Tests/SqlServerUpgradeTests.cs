using ClinicBilling.Api.Billing;
using ClinicBilling.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace ClinicBilling.Api.Tests;

// The ordinary API job reports this gate as skipped. The disposable SQL Server CI job
// supplies the connection and must run this test; InMemory cannot prove upgrade/rollback.
public sealed class SqlServerUpgradeFactAttribute : FactAttribute
{
    public SqlServerUpgradeFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CLINIC_UPGRADE_CONNECTION_STRING")))
            Skip = "Requires CLINIC_UPGRADE_CONNECTION_STRING for a disposable SQL Server with database-creation permission.";
    }
}

public sealed class SqlServerUpgradeTests
{
    [SqlServerUpgradeFact]
    public async Task ExistingBillingUpgradesWithoutInventedHistoryAndNewAuditCommitsAtomically()
    {
        var connection = new SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable("CLINIC_UPGRADE_CONNECTION_STRING"))
        {
            // Never migrate or delete the database named by the caller. Only this unique
            // test-owned database is created, changed and removed on the supplied server.
            InitialCatalog = "ClinicBillingUpgrade_" + Guid.NewGuid().ToString("N"),
            Pooling = false
        };
        var options = new DbContextOptionsBuilder<ClinicBillingDbContext>()
            .UseSqlServer(connection.ConnectionString).Options;

        try
        {
            await using (var oldDatabase = new ClinicBillingDbContext(options))
            {
                await oldDatabase.GetService<IMigrator>().MigrateAsync("20261205000100_InitialBilling");
                Assert.Equal(new[] { "20261205000100_InitialBilling" },
                    await oldDatabase.Database.GetAppliedMigrationsAsync());
                var invoice = await oldDatabase.Invoices.SingleAsync(row => row.InvoiceReference == "INV-100");
                invoice.OutstandingCents = 4000;
                oldDatabase.Payments.Add(new Payment
                {
                    ProviderReference = "LEGACY-060", AmountCents = 6000,
                    InvoiceReference = "INV-100", MatchReason = "Fictional pre-upgrade receipt"
                });
                await oldDatabase.SaveChangesAsync();
            }

            await using (var upgraded = new ClinicBillingDbContext(options))
            {
                await upgraded.Database.MigrateAsync();
                Assert.False(upgraded.Database.HasPendingModelChanges());
                Assert.Equal(new[] { "20261205000100_InitialBilling", "20261205000200_StaffAccess" },
                    await upgraded.Database.GetAppliedMigrationsAsync());
                var legacy = await upgraded.Payments.AsNoTracking().SingleAsync();
                Assert.Equal("LEGACY-060", legacy.ProviderReference);
                Assert.Equal(6000, legacy.AmountCents);
                Assert.Null(legacy.OriginalInvoiceReference);
                Assert.Equal("INV-100", legacy.InvoiceReference);
                Assert.Equal("Fictional pre-upgrade receipt", legacy.MatchReason);
                Assert.Equal(4000, await Outstanding(upgraded, "INV-100"));
                Assert.Empty(await upgraded.StaffUsers.ToListAsync());
                Assert.Empty(await upgraded.MatchAudits.ToListAsync());
                Assert.Equal(new PaymentAuditView("legacy", null),
                    await new PaymentService(upgraded).GetAuditAsync("LEGACY-060", CancellationToken.None));
                upgraded.StaffUsers.AddRange(Staff("upgrade-alex", "Alex Upgrade"), Staff("upgrade-casey", "Casey Upgrade"));
                await upgraded.SaveChangesAsync();
            }

            MatchAuditView original;
            await using (var firstRequest = new ClinicBillingDbContext(options))
            {
                var service = new PaymentService(firstRequest);
                Assert.Equal(201, (await service.ImportAsync("UPGRADE-075", 7500, null, CancellationToken.None)).StatusCode);
                var beforeMatch = DateTimeOffset.UtcNow;
                var result = await service.MatchAsync("UPGRADE-075", "INV-075-B", "Fictional upgraded receipt",
                    new MatchActor("upgrade-alex", "Alex Upgrade"), CancellationToken.None);
                Assert.Equal(new PaymentResult(200, new PaymentView("UPGRADE-075", 7500, "INV-075-B", "applied", 0)), result);
                var history = await service.GetAuditAsync("UPGRADE-075", CancellationToken.None);
                Assert.NotNull(history);
                Assert.Equal("attributed", history.Status);
                original = Assert.IsType<MatchAuditView>(history.Audit);
                Assert.Equal("upgrade-alex", original.ActorId);
                Assert.Equal("Alex Upgrade", original.ActorDisplayName);
                Assert.Equal("Fictional upgraded receipt", original.Reason);
                Assert.Equal(TimeSpan.Zero, original.MatchedAtUtc.Offset);
                Assert.InRange(original.MatchedAtUtc, beforeMatch, DateTimeOffset.UtcNow);
            }

            // A separate request with another permitted staff identity cannot rewrite history.
            await using (var replayRequest = new ClinicBillingDbContext(options))
            {
                var service = new PaymentService(replayRequest);
                var replay = await service.MatchAsync("UPGRADE-075", "INV-075-B", "Fictional upgraded receipt",
                    new MatchActor("upgrade-casey", "Casey Upgrade"), CancellationToken.None);
                Assert.Equal(200, replay.StatusCode);
                Assert.Equal(0, replay.Payment?.OutstandingCents);
                Assert.Equal(new PaymentAuditView("attributed", original),
                    await service.GetAuditAsync("UPGRADE-075", CancellationToken.None));
                Assert.Equal(1, await replayRequest.MatchAudits.CountAsync());
                Assert.Equal(7500, await Outstanding(replayRequest, "INV-075-A"));
                Assert.Equal(4000, await Outstanding(replayRequest, "INV-100"));
                var legacyRetry = await service.MatchAsync("LEGACY-060", "INV-100", "Fictional pre-upgrade receipt",
                    new MatchActor("upgrade-casey", "Casey Upgrade"), CancellationToken.None);
                Assert.Equal(200, legacyRetry.StatusCode);
                Assert.Equal(new PaymentAuditView("legacy", null),
                    await service.GetAuditAsync("LEGACY-060", CancellationToken.None));
            }

            await using (var importRequest = new ClinicBillingDbContext(options))
            {
                var result = await new PaymentService(importRequest).ImportAsync("ROLLBACK-001", 100, null, CancellationToken.None);
                Assert.Equal(201, result.StatusCode);
            }
            // A failed audit insert must roll back the allocation and invoice update too.
            // The missing actor deliberately triggers SQL Server's FK constraint at SaveChanges.
            await using (var failingRequest = new ClinicBillingDbContext(options))
            {
                await Assert.ThrowsAsync<DbUpdateException>(() => new PaymentService(failingRequest).MatchAsync(
                    "ROLLBACK-001", "INV-075-A", "Fictional rollback check",
                    new MatchActor("missing-actor", "Missing actor"), CancellationToken.None));
            }
            await using (var persisted = new ClinicBillingDbContext(options))
            {
                var rolledBack = await persisted.Payments.AsNoTracking()
                    .SingleAsync(payment => payment.ProviderReference == "ROLLBACK-001");
                Assert.Null(rolledBack.InvoiceReference);
                Assert.Null(rolledBack.MatchReason);
                Assert.Equal(7500, await Outstanding(persisted, "INV-075-A"));
                Assert.Equal(0, await Outstanding(persisted, "INV-075-B"));
                Assert.Equal(1, await persisted.MatchAudits.CountAsync());
                Assert.Equal(new PaymentAuditView("attributed", original),
                    await new PaymentService(persisted).GetAuditAsync("UPGRADE-075", CancellationToken.None));
            }
        }
        finally
        {
            await using var cleanup = new ClinicBillingDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private static Task<int> Outstanding(ClinicBillingDbContext database, string reference) =>
        database.Invoices.AsNoTracking().Where(row => row.InvoiceReference == reference)
            .Select(row => row.OutstandingCents).SingleAsync();

    private static StaffUser Staff(string id, string displayName)
    {
        var user = new StaffUser
        {
            Id = id, Username = id + ".demo", NormalizedUsername = (id + ".demo").ToUpperInvariant(),
            DisplayName = displayName, Role = "receptionist", PasswordHash = "pending", Enabled = true
        };
        user.PasswordHash = new PasswordHasher<StaffUser>().HashPassword(user, Guid.NewGuid().ToString("N"));
        return user;
    }
}
