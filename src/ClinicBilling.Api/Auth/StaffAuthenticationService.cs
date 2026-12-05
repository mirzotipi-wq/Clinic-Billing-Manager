using ClinicBilling.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ClinicBilling.Api.Auth;

internal sealed class UnknownStaffPassword
{
    private static readonly StaffUser Placeholder = new()
    {
        Id = "unknown", Username = "unknown", NormalizedUsername = "UNKNOWN",
        DisplayName = "Unknown", Role = StaffAccess.Reviewer, PasswordHash = "unused"
    };
    public StaffUser User => Placeholder;
    public string Hash { get; } = new PasswordHasher<StaffUser>()
        .HashPassword(Placeholder, Guid.NewGuid().ToString("N"));
}

internal sealed class StaffAuthenticationService(ClinicBillingDbContext database,
    PasswordHasher<StaffUser> hasher, UnknownStaffPassword unknown)
{
    public async Task<StaffUser?> AuthenticateAsync(string username, string password, CancellationToken ct)
    {
        var normalized = username.Trim().ToUpperInvariant();
        var staff = await database.StaffUsers.SingleOrDefaultAsync(user => user.NormalizedUsername == normalized, ct);
        var result = hasher.VerifyHashedPassword(staff ?? unknown.User, staff?.PasswordHash ?? unknown.Hash, password);
        if (staff is null || !staff.Enabled || !StaffAccess.IsKnownRole(staff.Role)
            || result == PasswordVerificationResult.Failed)
            return null;

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            staff.PasswordHash = hasher.HashPassword(staff, password);
            await database.SaveChangesAsync(ct);
        }
        return staff;
    }
}
