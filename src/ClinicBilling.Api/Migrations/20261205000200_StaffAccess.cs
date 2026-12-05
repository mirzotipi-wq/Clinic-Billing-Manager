using ClinicBilling.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ClinicBilling.Api.Migrations;

[DbContext(typeof(ClinicBillingDbContext))]
[Migration("20261205000200_StaffAccess")]
public sealed class StaffAccess : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "StaffUsers", schema: "dbo",
            columns: table => new
            {
                Id = table.Column<string>(type: "varchar(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                Username = table.Column<string>(type: "nvarchar(64)", nullable: false),
                NormalizedUsername = table.Column<string>(type: "nvarchar(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                DisplayName = table.Column<string>(type: "nvarchar(100)", nullable: false),
                Role = table.Column<string>(type: "varchar(32)", nullable: false, collation: "Latin1_General_100_BIN2"),
                PasswordHash = table.Column<string>(type: "varchar(512)", nullable: false),
                Enabled = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StaffUsers", row => row.Id);
                table.CheckConstraint("CK_StaffUsers_Id", StaffIdCheck);
                table.CheckConstraint("CK_StaffUsers_Role", StaffRoleCheck);
                table.CheckConstraint("CK_StaffUsers_RequiredText", StaffTextCheck);
            });

        migrationBuilder.CreateTable(
            name: "MatchAudits", schema: "dbo",
            columns: table => new
            {
                ProviderReference = table.Column<string>(type: "varchar(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                InvoiceReference = table.Column<string>(type: "varchar(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                ActorId = table.Column<string>(type: "varchar(64)", nullable: false, collation: "Latin1_General_100_BIN2"),
                ActorDisplayName = table.Column<string>(type: "nvarchar(100)", nullable: false),
                MatchedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset(7)", nullable: false),
                Reason = table.Column<string>(type: "nvarchar(240)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MatchAudits", row => row.ProviderReference);
                table.CheckConstraint("CK_MatchAudits_RequiredText", AuditTextCheck);
                table.CheckConstraint("CK_MatchAudits_Utc", AuditUtcCheck);
                table.ForeignKey("FK_MatchAudits_Payments_ProviderReference", row => row.ProviderReference,
                    "Payments", "ProviderReference", principalSchema: "dbo");
                table.ForeignKey("FK_MatchAudits_Invoices_InvoiceReference", row => row.InvoiceReference,
                    "Invoices", "InvoiceReference", principalSchema: "dbo");
                table.ForeignKey("FK_MatchAudits_StaffUsers_ActorId", row => row.ActorId,
                    "StaffUsers", "Id", principalSchema: "dbo");
            });

        migrationBuilder.CreateIndex("IX_StaffUsers_NormalizedUsername", "StaffUsers", "NormalizedUsername",
            schema: "dbo", unique: true);
        migrationBuilder.CreateIndex("IX_MatchAudits_ActorId", "MatchAudits", "ActorId", schema: "dbo");
        migrationBuilder.CreateIndex("IX_MatchAudits_InvoiceReference", "MatchAudits", "InvoiceReference", schema: "dbo");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("MatchAudits", "dbo");
        migrationBuilder.DropTable("StaffUsers", "dbo");
    }

    private const string StaffIdCheck =
        "DATALENGTH([Id]) > 0 AND [Id] NOT LIKE '%[^A-Za-z0-9_-]%' AND DATALENGTH([Id]) = LEN([Id])";
    private const string StaffRoleCheck = "[Role] IN ('receptionist', 'reviewer')";
    private const string StaffTextCheck =
        "LEN(LTRIM(RTRIM([Username]))) > 0 AND LEN(LTRIM(RTRIM([NormalizedUsername]))) > 0 AND " +
        "LEN(LTRIM(RTRIM([DisplayName]))) > 0 AND LEN(LTRIM(RTRIM([PasswordHash]))) > 0";
    private const string AuditTextCheck =
        "LEN(LTRIM(RTRIM([ActorDisplayName]))) > 0 AND LEN(LTRIM(RTRIM([Reason]))) > 0";
    private const string AuditUtcCheck = "DATEPART(TZOFFSET, [MatchedAtUtc]) = 0";

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildStaffAccessModel(modelBuilder);

    // Frozen metadata: upgrading must not rewrite old billing records or invent historic actors.
    internal static void BuildStaffAccessModel(ModelBuilder model)
    {
        InitialBilling.BuildInitialModel(model);
        const string staff = "ClinicBilling.Api.Data.StaffUser";
        const string audit = "ClinicBilling.Api.Data.MatchAudit";
        model.Entity(staff, entity =>
        {
            entity.Property<string>("Id").HasMaxLength(64).IsUnicode(false).HasColumnType("varchar(64)").UseCollation("Latin1_General_100_BIN2");
            entity.Property<string>("Username").IsRequired().HasMaxLength(64).HasColumnType("nvarchar(64)");
            entity.Property<string>("NormalizedUsername").IsRequired().HasMaxLength(64).HasColumnType("nvarchar(64)").UseCollation("Latin1_General_100_BIN2");
            entity.Property<string>("DisplayName").IsRequired().HasMaxLength(100).HasColumnType("nvarchar(100)");
            entity.Property<string>("Role").IsRequired().HasMaxLength(32).IsUnicode(false).HasColumnType("varchar(32)").UseCollation("Latin1_General_100_BIN2");
            entity.Property<string>("PasswordHash").IsRequired().HasMaxLength(512).IsUnicode(false).HasColumnType("varchar(512)");
            entity.Property<bool>("Enabled").HasColumnType("bit");
            entity.HasKey("Id");
            entity.HasIndex("NormalizedUsername").IsUnique();
            entity.ToTable("StaffUsers", "dbo", table =>
            {
                table.HasCheckConstraint("CK_StaffUsers_Id", StaffIdCheck);
                table.HasCheckConstraint("CK_StaffUsers_Role", StaffRoleCheck);
                table.HasCheckConstraint("CK_StaffUsers_RequiredText", StaffTextCheck);
            });
        });
        model.Entity(audit, entity =>
        {
            entity.Property<string>("ProviderReference").HasMaxLength(64).IsUnicode(false).HasColumnType("varchar(64)").UseCollation("Latin1_General_100_BIN2");
            entity.Property<string>("InvoiceReference").IsRequired().HasMaxLength(64).IsUnicode(false).HasColumnType("varchar(64)").UseCollation("Latin1_General_100_BIN2");
            entity.Property<string>("ActorId").IsRequired().HasMaxLength(64).IsUnicode(false).HasColumnType("varchar(64)").UseCollation("Latin1_General_100_BIN2");
            entity.Property<string>("ActorDisplayName").IsRequired().HasMaxLength(100).HasColumnType("nvarchar(100)");
            entity.Property<DateTimeOffset>("MatchedAtUtc").HasColumnType("datetimeoffset(7)");
            entity.Property<string>("Reason").IsRequired().HasMaxLength(240).HasColumnType("nvarchar(240)");
            entity.HasKey("ProviderReference");
            entity.HasIndex("ActorId");
            entity.HasIndex("InvoiceReference");
            entity.ToTable("MatchAudits", "dbo", table =>
            {
                table.HasCheckConstraint("CK_MatchAudits_RequiredText", AuditTextCheck);
                table.HasCheckConstraint("CK_MatchAudits_Utc", AuditUtcCheck);
            });
            entity.HasOne("ClinicBilling.Api.Data.Payment").WithOne().HasForeignKey(audit, "ProviderReference")
                .OnDelete(DeleteBehavior.NoAction).IsRequired();
            entity.HasOne("ClinicBilling.Api.Data.Invoice").WithMany().HasForeignKey("InvoiceReference")
                .OnDelete(DeleteBehavior.NoAction).IsRequired();
            entity.HasOne(staff).WithMany().HasForeignKey("ActorId").OnDelete(DeleteBehavior.NoAction).IsRequired();
        });
    }
}
