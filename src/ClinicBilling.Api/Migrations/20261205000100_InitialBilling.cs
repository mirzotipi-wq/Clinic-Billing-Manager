using ClinicBilling.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ClinicBilling.Api.Migrations;

[DbContext(typeof(ClinicBillingDbContext))]
[Migration("20261205000100_InitialBilling")]
public sealed class InitialBilling : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Invoices", schema: "dbo",
            columns: table => new
            {
                InvoiceReference = table.Column<string>(type: "varchar(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                TotalCents = table.Column<int>(type: "int", nullable: false),
                OutstandingCents = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Invoices", row => row.InvoiceReference);
                table.CheckConstraint("CK_Invoices_Reference", InvoiceReferenceCheck);
                table.CheckConstraint("CK_Invoices_Balance", InvoiceBalanceCheck);
            });
        migrationBuilder.CreateTable(
            name: "Payments", schema: "dbo",
            columns: table => new
            {
                ProviderReference = table.Column<string>(type: "varchar(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                AmountCents = table.Column<int>(type: "int", nullable: false),
                OriginalInvoiceReference = table.Column<string>(type: "varchar(64)", nullable: true, collation: "Latin1_General_100_BIN2"),
                InvoiceReference = table.Column<string>(type: "varchar(64)", nullable: true, collation: "Latin1_General_100_BIN2"),
                MatchReason = table.Column<string>(type: "nvarchar(240)", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Payments", row => row.ProviderReference);
                table.CheckConstraint("CK_Payments_ProviderReference", ProviderReferenceCheck);
                table.CheckConstraint("CK_Payments_Amount", PaymentAmountCheck);
                table.CheckConstraint("CK_Payments_Allocation", AllocationCheck);
                table.ForeignKey("FK_Payments_Invoices_InvoiceReference", row => row.InvoiceReference, "Invoices", "InvoiceReference", principalSchema: "dbo");
                table.ForeignKey("FK_Payments_Invoices_OriginalInvoiceReference", row => row.OriginalInvoiceReference, "Invoices", "InvoiceReference", principalSchema: "dbo");
            });
        migrationBuilder.CreateIndex("IX_Payments_InvoiceReference", "Payments", "InvoiceReference", schema: "dbo");
        migrationBuilder.CreateIndex("IX_Payments_OriginalInvoiceReference", "Payments", "OriginalInvoiceReference", schema: "dbo");

        // Seed once as part of this migration. Restarting must preserve all allocations.
        migrationBuilder.InsertData(
            schema: "dbo", table: "Invoices",
            columns: ["InvoiceReference", "TotalCents", "OutstandingCents"],
            columnTypes: ["varchar(64)", "int", "int"],
            values: new object[,]
            {
                { "INV-080-A", 8000, 8000 },
                { "INV-080-B", 8000, 8000 },
                { "INV-100", 10000, 10000 },
                { "INV-075-A", 7500, 7500 },
                { "INV-075-B", 7500, 7500 }
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("Payments", "dbo");
        migrationBuilder.DropTable("Invoices", "dbo");
    }

    private const string InvoiceReferenceCheck = "DATALENGTH([InvoiceReference]) > 0 AND [InvoiceReference] NOT LIKE '%[^A-Za-z0-9_-]%' AND DATALENGTH([InvoiceReference]) = LEN([InvoiceReference])";
    private const string InvoiceBalanceCheck = "[TotalCents] > 0 AND [OutstandingCents] BETWEEN 0 AND [TotalCents]";
    private const string ProviderReferenceCheck = "DATALENGTH([ProviderReference]) > 0 AND [ProviderReference] NOT LIKE '%[^A-Za-z0-9_-]%' AND DATALENGTH([ProviderReference]) = LEN([ProviderReference])";
    private const string PaymentAmountCheck = "[AmountCents] > 0";
    private const string AllocationCheck =
        "([OriginalInvoiceReference] IS NULL AND [InvoiceReference] IS NULL AND [MatchReason] IS NULL) OR " +
        "([OriginalInvoiceReference] IS NOT NULL AND [InvoiceReference] IS NOT NULL AND [InvoiceReference] = [OriginalInvoiceReference] AND [MatchReason] IS NULL) OR " +
        "([OriginalInvoiceReference] IS NULL AND [InvoiceReference] IS NOT NULL AND [MatchReason] IS NOT NULL AND LEN(LTRIM(RTRIM([MatchReason]))) > 0)";

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildInitialModel(modelBuilder);

    // Frozen migration metadata. Keep it independent of future changes to the live DbContext.
    internal static void BuildInitialModel(ModelBuilder model)
    {
        model.HasDefaultSchema("dbo");
        model.HasAnnotation("ProductVersion", "10.0.15");
        model.HasAnnotation("Relational:MaxIdentifierLength", 128);
        model.UseIdentityColumns();
        const string invoice = "ClinicBilling.Api.Data.Invoice";
        const string payment = "ClinicBilling.Api.Data.Payment";
        model.Entity(invoice, entity =>
        {
            entity.Property<string>("InvoiceReference").HasMaxLength(64).IsUnicode(false).HasColumnType("varchar(64)").UseCollation("Latin1_General_100_BIN2");
            entity.Property<int>("TotalCents").HasColumnType("int");
            entity.Property<int>("OutstandingCents").HasColumnType("int");
            entity.HasKey("InvoiceReference");
            entity.ToTable("Invoices", "dbo", table =>
            {
                table.HasCheckConstraint("CK_Invoices_Reference", InvoiceReferenceCheck);
                table.HasCheckConstraint("CK_Invoices_Balance", InvoiceBalanceCheck);
            });
        });
        model.Entity(payment, entity =>
        {
            entity.Property<string>("ProviderReference").HasMaxLength(64).IsUnicode(false).HasColumnType("varchar(64)").UseCollation("Latin1_General_100_BIN2");
            entity.Property<int>("AmountCents").HasColumnType("int");
            entity.Property<string>("OriginalInvoiceReference").HasMaxLength(64).IsUnicode(false).HasColumnType("varchar(64)").UseCollation("Latin1_General_100_BIN2");
            entity.Property<string>("InvoiceReference").HasMaxLength(64).IsUnicode(false).HasColumnType("varchar(64)").UseCollation("Latin1_General_100_BIN2");
            entity.Property<string>("MatchReason").HasMaxLength(240).HasColumnType("nvarchar(240)");
            entity.HasKey("ProviderReference");
            entity.HasIndex("InvoiceReference");
            entity.HasIndex("OriginalInvoiceReference");
            entity.ToTable("Payments", "dbo", table =>
            {
                table.HasCheckConstraint("CK_Payments_ProviderReference", ProviderReferenceCheck);
                table.HasCheckConstraint("CK_Payments_Amount", PaymentAmountCheck);
                table.HasCheckConstraint("CK_Payments_Allocation", AllocationCheck);
            });
            entity.HasOne(invoice).WithMany().HasForeignKey("InvoiceReference").OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(invoice).WithMany().HasForeignKey("OriginalInvoiceReference").OnDelete(DeleteBehavior.NoAction);
        });
    }
}
