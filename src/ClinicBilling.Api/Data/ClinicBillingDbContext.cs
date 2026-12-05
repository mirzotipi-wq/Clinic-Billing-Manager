using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicBilling.Api.Data;

internal sealed class ClinicBillingDbContext(DbContextOptions<ClinicBillingDbContext> options)
    : DbContext(options)
{
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<StaffUser> StaffUsers => Set<StaffUser>();
    public DbSet<MatchAudit> MatchAudits => Set<MatchAudit>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        RejectAuditRewrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        RejectAuditRewrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void RejectAuditRewrites()
    {
        ChangeTracker.DetectChanges();
        if (ChangeTracker.Entries<MatchAudit>().Any(entry =>
            entry.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Recorded match audits cannot be changed or deleted.");
    }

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

        var staff = modelBuilder.Entity<StaffUser>();
        staff.HasKey(user => user.Id);
        ConfigureReference(staff.Property(user => user.Id));
        staff.Property(user => user.Username).HasMaxLength(64);
        staff.Property(user => user.NormalizedUsername).HasMaxLength(64)
            .UseCollation("Latin1_General_100_BIN2");
        staff.Property(user => user.DisplayName).HasMaxLength(100);
        staff.Property(user => user.Role).HasMaxLength(32).IsUnicode(false)
            .UseCollation("Latin1_General_100_BIN2");
        staff.Property(user => user.PasswordHash).HasMaxLength(512).IsUnicode(false);
        staff.HasIndex(user => user.NormalizedUsername).IsUnique();
        staff.ToTable("StaffUsers", table =>
        {
            table.HasCheckConstraint("CK_StaffUsers_Id", ReferenceCheck("Id"));
            table.HasCheckConstraint("CK_StaffUsers_Role", "[Role] IN ('receptionist', 'reviewer')");
            table.HasCheckConstraint("CK_StaffUsers_RequiredText",
                "LEN(LTRIM(RTRIM([Username]))) > 0 AND LEN(LTRIM(RTRIM([NormalizedUsername]))) > 0 AND " +
                "LEN(LTRIM(RTRIM([DisplayName]))) > 0 AND LEN(LTRIM(RTRIM([PasswordHash]))) > 0");
        });

        var audits = modelBuilder.Entity<MatchAudit>();
        audits.HasKey(audit => audit.ProviderReference);
        ConfigureReference(audits.Property(audit => audit.ProviderReference));
        ConfigureReference(audits.Property(audit => audit.InvoiceReference));
        ConfigureReference(audits.Property(audit => audit.ActorId));
        audits.Property(audit => audit.ActorDisplayName).HasMaxLength(100);
        audits.Property(audit => audit.MatchedAtUtc).HasColumnType("datetimeoffset(7)");
        audits.Property(audit => audit.Reason).HasMaxLength(240);
        audits.HasOne<Payment>().WithOne().HasForeignKey<MatchAudit>(audit => audit.ProviderReference)
            .OnDelete(DeleteBehavior.NoAction);
        audits.HasOne<Invoice>().WithMany().HasForeignKey(audit => audit.InvoiceReference)
            .OnDelete(DeleteBehavior.NoAction);
        audits.HasOne<StaffUser>().WithMany().HasForeignKey(audit => audit.ActorId)
            .OnDelete(DeleteBehavior.NoAction);
        audits.ToTable("MatchAudits", table =>
        {
            table.HasCheckConstraint("CK_MatchAudits_RequiredText",
                "LEN(LTRIM(RTRIM([ActorDisplayName]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0");
            table.HasCheckConstraint("CK_MatchAudits_Utc", "DATEPART(TZOFFSET, [MatchedAtUtc]) = 0");
        });
    }

    private static void ConfigureReference(PropertyBuilder property) =>
        property.HasMaxLength(64).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");

    private static string ReferenceCheck(string column) =>
        $"DATALENGTH([{column}]) > 0 AND [{column}] NOT LIKE '%[^A-Za-z0-9_-]%' AND DATALENGTH([{column}]) = LEN([{column}])";
}
