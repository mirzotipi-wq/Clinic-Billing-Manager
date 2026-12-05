using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicBilling.Api.Data;

internal sealed class ClinicBillingDbContext(DbContextOptions<ClinicBillingDbContext> options)
    : DbContext(options)
{
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<Payment> Payments => Set<Payment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("dbo");
        var invoices = modelBuilder.Entity<Invoice>();
        invoices.HasKey(invoice => invoice.InvoiceReference);
        ConfigureReference(invoices.Property(invoice => invoice.InvoiceReference));
        invoices.ToTable("Invoices", table =>
        {
            table.HasCheckConstraint("CK_Invoices_Reference", ReferenceCheck("InvoiceReference"));
            table.HasCheckConstraint("CK_Invoices_Balance",
                "[TotalCents] > 0 AND [OutstandingCents] BETWEEN 0 AND [TotalCents]");
        });

        var payments = modelBuilder.Entity<Payment>();
        payments.HasKey(payment => payment.ProviderReference);
        ConfigureReference(payments.Property(payment => payment.ProviderReference));
        ConfigureReference(payments.Property(payment => payment.OriginalInvoiceReference));
        ConfigureReference(payments.Property(payment => payment.InvoiceReference));
        payments.Property(payment => payment.MatchReason).HasMaxLength(240);
        payments.Property(payment => payment.AmountCents).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
        payments.Property(payment => payment.OriginalInvoiceReference).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
        payments.HasOne<Invoice>().WithMany().HasForeignKey(payment => payment.InvoiceReference)
            .OnDelete(DeleteBehavior.NoAction);
        payments.HasOne<Invoice>().WithMany().HasForeignKey(payment => payment.OriginalInvoiceReference)
            .OnDelete(DeleteBehavior.NoAction);
        payments.ToTable("Payments", table =>
        {
            table.HasCheckConstraint("CK_Payments_ProviderReference", ReferenceCheck("ProviderReference"));
            table.HasCheckConstraint("CK_Payments_Amount", "[AmountCents] > 0");
            table.HasCheckConstraint("CK_Payments_Allocation",
                "([OriginalInvoiceReference] IS NULL AND [InvoiceReference] IS NULL AND [MatchReason] IS NULL) OR " +
                "([OriginalInvoiceReference] IS NOT NULL AND [InvoiceReference] IS NOT NULL AND [InvoiceReference] = [OriginalInvoiceReference] AND [MatchReason] IS NULL) OR " +
                "([OriginalInvoiceReference] IS NULL AND [InvoiceReference] IS NOT NULL AND [MatchReason] IS NOT NULL AND LEN(LTRIM(RTRIM([MatchReason]))) > 0)");
        });
    }

    private static void ConfigureReference(PropertyBuilder property) =>
        property.HasMaxLength(64).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");

    private static string ReferenceCheck(string column) =>
        $"DATALENGTH([{column}]) > 0 AND [{column}] NOT LIKE '%[^A-Za-z0-9_-]%' AND DATALENGTH([{column}]) = LEN([{column}])";
}
