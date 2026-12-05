namespace ClinicBilling.Api.Data;

internal sealed class StaffUser
{
    public required string Id { get; init; }
    public required string Username { get; set; }
    public required string NormalizedUsername { get; set; }
    public required string DisplayName { get; set; }
    public required string Role { get; set; }
    public required string PasswordHash { get; set; }
    public bool Enabled { get; set; } = true;
}
