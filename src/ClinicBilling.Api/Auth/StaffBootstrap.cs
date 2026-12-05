using ClinicBilling.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ClinicBilling.Api.Auth;

internal static class StaffBootstrap
{
    public static async Task BootstrapStaffAsync(this WebApplication app)
    {
        if (!app.Configuration.GetValue<bool>("StaffBootstrap:Enabled")) return;
        if (!app.Environment.IsDevelopment())
            throw new InvalidOperationException("Staff bootstrap is allowed only in Development.");
        var receptionistPassword = app.Configuration["StaffBootstrap:ReceptionistPassword"];
        var reviewerPassword = app.Configuration["StaffBootstrap:ReviewerPassword"];
        if (receptionistPassword is not { Length: >= 12 and <= 1024 }
            || reviewerPassword is not { Length: >= 12 and <= 1024 }
            || receptionistPassword == reviewerPassword)
            throw new InvalidOperationException("Configure two different staff bootstrap passwords of 12 to 1024 characters.");

        await using var scope = app.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ClinicBillingDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher<StaffUser>>();
        await AddMissingAsync("staff-receptionist", "receptionist.demo", "Alex Receptionist",
            StaffAccess.Receptionist, receptionistPassword);
        await AddMissingAsync("staff-reviewer", "reviewer.demo", "Riley Reviewer",
            StaffAccess.Reviewer, reviewerPassword);
        await database.SaveChangesAsync();

        async Task AddMissingAsync(string id, string username, string displayName, string role, string password)
        {
            var normalized = username.ToUpperInvariant();
            var existing = await database.StaffUsers
                .Where(user => user.Id == id || user.NormalizedUsername == normalized).ToListAsync();
            if (existing.Count > 0)
            {
                if (existing.Count != 1 || existing[0].Id != id || existing[0].NormalizedUsername != normalized)
                    throw new InvalidOperationException("A configured staff bootstrap identity conflicts with an existing account.");
                return;
            }
            var staff = new StaffUser
            {
                Id = id, Username = username, NormalizedUsername = normalized,
                DisplayName = displayName, Role = role, PasswordHash = "pending", Enabled = true
            };
            staff.PasswordHash = hasher.HashPassword(staff, password);
            database.StaffUsers.Add(staff);
        }
    }
}
