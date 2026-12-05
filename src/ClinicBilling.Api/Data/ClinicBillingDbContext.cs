using Microsoft.EntityFrameworkCore;

namespace ClinicBilling.Api.Data;

internal sealed class ClinicBillingDbContext(DbContextOptions<ClinicBillingDbContext> options)
    : DbContext(options);
