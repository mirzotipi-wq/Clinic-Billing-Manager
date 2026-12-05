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

    private static ClinicBillingDbContext CreateContext() => new(
        new DbContextOptionsBuilder<ClinicBillingDbContext>()
            .UseSqlServer("Server=localhost;Database=ClinicBilling")
            .Options);
}
