using ClinicBilling.Api.Billing;
using ClinicBilling.Api.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ClinicBilling.Api.Tests;

// These checks exercise read semantics only. SQL Server transaction and lock behavior
// is verified by the live integration suite rather than this in-memory provider.
public sealed class PaymentAuditTests
{
    [Fact]
    public async Task MissingPaymentHasNoAuditResponse()
    {
        await using var database = CreateContext();
        var service = new PaymentService(database);

        Assert.Null(await service.GetAuditAsync("MISSING", CancellationToken.None));
    }

    [Theory]
    [InlineData(null, null, null, "not_manually_matched")]
    [InlineData("INV-100", "INV-100", null, "not_manually_matched")]
    [InlineData(null, "INV-100", "Legacy receipt verified", "legacy")]
    public async Task MissingAttributionDistinguishesLegacyMatchesFromOtherPayments(
        string? originalInvoice, string? invoice, string? reason, string expectedStatus)
    {
        await using var database = CreateContext();
        database.Payments.Add(new Payment
        {
            ProviderReference = "PAY-READ",
            AmountCents = 100,
            OriginalInvoiceReference = originalInvoice,
            InvoiceReference = invoice,
            MatchReason = reason
        });
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();
        var service = new PaymentService(database);

        var result = await service.GetAuditAsync("PAY-READ", CancellationToken.None);

        Assert.Equal(new PaymentAuditView(expectedStatus, null), result);
        Assert.Empty(database.MatchAudits);
    }

    [Fact]
    public async Task AttributedHistoryUsesSavedDecisionRatherThanCurrentStaffName()
    {
        await using var database = CreateContext();
        database.StaffUsers.Add(new StaffUser
        {
            Id = "staff-original",
            Username = "original.demo",
            NormalizedUsername = "ORIGINAL.DEMO",
            DisplayName = "Changed staff name",
            Role = "receptionist",
            PasswordHash = "unused-by-read-only-test"
        });
        database.Payments.Add(new Payment
        {
            ProviderReference = "PAY-READ",
            AmountCents = 100,
            InvoiceReference = "INV-100",
            MatchReason = "Receipt verified"
        });
        var matchedAt = new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
        database.MatchAudits.Add(new MatchAudit
        {
            ProviderReference = "PAY-READ",
            InvoiceReference = "INV-100",
            ActorId = "staff-original",
            ActorDisplayName = "Original staff name",
            MatchedAtUtc = matchedAt,
            Reason = "Receipt verified"
        });
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();
        var service = new PaymentService(database);

        var result = await service.GetAuditAsync("PAY-READ", CancellationToken.None);

        Assert.Equal(new PaymentAuditView("attributed", new MatchAuditView(
            "PAY-READ", "INV-100", "staff-original", "Original staff name", matchedAt, "Receipt verified")), result);
        Assert.Empty(database.ChangeTracker.Entries());
    }

    private static ClinicBillingDbContext CreateContext() => new(
        new DbContextOptionsBuilder<ClinicBillingDbContext>()
            .UseInMemoryDatabase("audit-reads-" + Guid.NewGuid())
            .Options);
}
