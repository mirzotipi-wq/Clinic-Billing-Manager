namespace ClinicBilling.Api.Data;

internal sealed class Payment
{
    public required string ProviderReference { get; init; }
    public required int AmountCents { get; init; }
    public string? OriginalInvoiceReference { get; init; }
    public string? InvoiceReference { get; set; }
    public string? MatchReason { get; set; }
}
