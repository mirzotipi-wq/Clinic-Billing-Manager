using ClinicBilling.Api.Data;
using ClinicBilling.Api.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Xunit;

namespace ClinicBilling.Api.Tests;

public sealed class BillingMigrationTests
{
    [Fact]
    public void SqlServerSnapshotMatchesCurrentModel()
    {
        using var database = CreateContext();

        Assert.False(database.Database.HasPendingModelChanges());
    }

    [Fact]
    public void InitialUpgradeIncludesConstraintsAndOneTimeFictionalFixture()
    {
        using var database = CreateContext();
        var migrator = database.GetService<IMigrator>();
        var script = migrator.GenerateScript(toMigration: "20261205000100_InitialBilling",
            options: MigrationsSqlGenerationOptions.Idempotent);

        Assert.Contains("__EFMigrationsHistory", script);
        Assert.Contains("IF NOT EXISTS", script);
        Assert.Contains("PRIMARY KEY ([ProviderReference])", script);
        Assert.Contains("COLLATE Latin1_General_100_BIN2", script);
        Assert.Contains("FOREIGN KEY ([OriginalInvoiceReference])", script);
        Assert.Contains("FOREIGN KEY ([InvoiceReference])", script);
        Assert.Contains("CK_Invoices_Balance", script);
        Assert.Contains("CK_Payments_Allocation", script);
        var seed = Assert.Single(new InitialBilling().UpOperations.OfType<InsertDataOperation>());
        Assert.Equal("Invoices", seed.Table);
        Assert.Equal(new[] { "InvoiceReference", "TotalCents", "OutstandingCents" }, seed.Columns);
        var expected = new Dictionary<string, int>
        {
            ["INV-080-A"] = 8000, ["INV-080-B"] = 8000, ["INV-100"] = 10000,
            ["INV-075-A"] = 7500, ["INV-075-B"] = 7500
        };
        Assert.Equal(expected.Count, seed.Values.GetLength(0));
        for (int row = 0; row < seed.Values.GetLength(0); row++)
        {
            var reference = Assert.IsType<string>(seed.Values[row, 0]);
            Assert.True(expected.Remove(reference, out var expectedCents));
            Assert.Equal(expectedCents, Assert.IsType<int>(seed.Values[row, 1]));
            Assert.Equal(expectedCents, Assert.IsType<int>(seed.Values[row, 2]));
        }
    }

    [Fact]
    public void StaffUpgradeAddsEvidenceWithoutRewritingExistingBillingOrSeedingCredentials()
    {
        using var database = CreateContext();
        var migrator = database.GetService<IMigrator>();
        var script = migrator.GenerateScript(fromMigration: "20261205000100_InitialBilling",
            toMigration: "20261205000200_StaffAccess", options: MigrationsSqlGenerationOptions.Idempotent);

        Assert.Contains("CREATE TABLE [dbo].[StaffUsers]", script);
        Assert.Contains("CREATE TABLE [dbo].[MatchAudits]", script);
        Assert.Contains("CREATE UNIQUE INDEX [IX_StaffUsers_NormalizedUsername]", script);
        Assert.Contains("FOREIGN KEY ([ProviderReference]) REFERENCES [dbo].[Payments]", script);
        Assert.Contains("FOREIGN KEY ([ActorId]) REFERENCES [dbo].[StaffUsers]", script);
        Assert.Contains("FOREIGN KEY ([InvoiceReference]) REFERENCES [dbo].[Invoices]", script);
        Assert.Contains("[Role] IN ('receptionist', 'reviewer')", script);
        Assert.Contains("DATEPART(TZOFFSET, [MatchedAtUtc]) = 0", script);
        Assert.Contains("CK_MatchAudits_RequiredText", script);
        Assert.DoesNotContain("ON DELETE CASCADE", script);

        // A pre-existing reason-only match remains untouched and therefore has no fabricated audit.
        var operations = new StaffAccess().UpOperations;
        Assert.All(operations, operation => Assert.True(
            operation is CreateTableOperation or CreateIndexOperation));
        Assert.Equal(new[] { "MatchAudits", "StaffUsers" },
            operations.OfType<CreateTableOperation>().Select(table => table.Name).Order());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RecordedAuditRejectsSynchronousMutationBeforeDatabaseAccess(bool delete, bool explicitSaveOption)
    {
        using var database = CreateContext();
        ChangeRecordedAudit(database, delete);

        var error = Assert.Throws<InvalidOperationException>(() =>
        {
            if (explicitSaveOption)
                database.SaveChanges(acceptAllChangesOnSuccess: false);
            else
                database.SaveChanges();
        });

        Assert.Equal("Recorded match audits cannot be changed or deleted.", error.Message);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RecordedAuditRejectsAsynchronousMutationBeforeDatabaseAccess(bool delete, bool explicitSaveOption)
    {
        using var database = CreateContext();
        ChangeRecordedAudit(database, delete);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => explicitSaveOption
            ? database.SaveChangesAsync(acceptAllChangesOnSuccess: false)
            : database.SaveChangesAsync());

        Assert.Equal("Recorded match audits cannot be changed or deleted.", error.Message);
    }

    private static void ChangeRecordedAudit(ClinicBillingDbContext database, bool delete)
    {
        var audit = new MatchAudit
        {
            ProviderReference = "AUDIT-001",
            InvoiceReference = "INV-100",
            ActorId = "staff-receptionist",
            ActorDisplayName = "Alex Receptionist",
            MatchedAtUtc = new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero),
            Reason = "Fictional receipt verified"
        };
        database.MatchAudits.Attach(audit);
        if (delete)
            database.MatchAudits.Remove(audit);
        else
            database.Entry(audit).Property(entry => entry.Reason).CurrentValue = "Rewritten history";
    }

    private static ClinicBillingDbContext CreateContext() => new(
        new DbContextOptionsBuilder<ClinicBillingDbContext>()
            .UseSqlServer("Server=localhost;Database=ClinicBilling")
            .Options);
}
