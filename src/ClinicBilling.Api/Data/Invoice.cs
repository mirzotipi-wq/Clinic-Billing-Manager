namespace ClinicBilling.Api.Data;

internal sealed class Invoice
{
    public required string InvoiceReference { get; init; }
    public required int TotalCents { get; init; }
    public required int OutstandingCents { get; set; }
}
