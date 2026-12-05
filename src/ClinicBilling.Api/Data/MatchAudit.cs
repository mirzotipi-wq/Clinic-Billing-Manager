namespace ClinicBilling.Api.Data;

internal sealed class MatchAudit
{
    public required string ProviderReference { get; init; }
    public required string InvoiceReference { get; init; }
    public required string ActorId { get; init; }
    public required string ActorDisplayName { get; init; }
    public required DateTimeOffset MatchedAtUtc { get; init; }
    public required string Reason { get; init; }
}
