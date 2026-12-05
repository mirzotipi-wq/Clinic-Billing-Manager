using ClinicBilling.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace ClinicBilling.Api.Migrations;

[DbContext(typeof(ClinicBillingDbContext))]
internal sealed class ClinicBillingDbContextModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder) => StaffAccess.BuildStaffAccessModel(modelBuilder);
}
