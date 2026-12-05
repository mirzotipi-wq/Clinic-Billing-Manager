using System.Text.Json.Serialization;

namespace ClinicBilling.Api.Billing;

internal sealed record InvoiceView(string InvoiceReference, int TotalCents, int OutstandingCents);

internal sealed record PaymentView(
    string ProviderReference, int AmountCents, string? InvoiceReference, string Status, int? OutstandingCents);

internal sealed record PaymentResult(int StatusCode, PaymentView? Payment = null, string? Code = null);

// This value is constructed from the validated server session, never from a request body.
internal sealed record MatchActor(string StaffId, string DisplayName);

internal sealed record MatchAuditView(
    string ProviderReference, string InvoiceReference, string ActorId, string ActorDisplayName,
    DateTimeOffset MatchedAtUtc, string Reason);

internal sealed record PaymentAuditView(string Status, MatchAuditView? Audit);

internal static class PaymentInput
{
    public static string? NormalizeReference(string? value)
    {
        var reference = value?.Trim();
        if (reference is not { Length: >= 1 and <= 64 })
            return null;

        foreach (var character in reference)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_')
                return null;
        }

        return reference;
    }
}

internal sealed record ImportPaymentRequest(
    string? ProviderReference,
    [property: JsonNumberHandling(JsonNumberHandling.Strict)] int AmountCents,
    string? InvoiceReference)
{
    public bool TryNormalize(out ImportPaymentRequest normalized)
    {
        var provider = PaymentInput.NormalizeReference(ProviderReference);
        var invoice = PaymentInput.NormalizeReference(InvoiceReference);
        normalized = this with { ProviderReference = provider, InvoiceReference = invoice };
        return provider is not null && AmountCents > 0 && (InvoiceReference is null || invoice is not null);
    }
}

internal sealed record MatchPaymentRequest(string? InvoiceReference, string? Reason)
{
    public bool TryNormalize(out MatchPaymentRequest normalized)
    {
        var invoice = PaymentInput.NormalizeReference(InvoiceReference);
        var reason = Reason?.Trim();
        normalized = this with { InvoiceReference = invoice, Reason = reason };
        return invoice is not null && reason is { Length: >= 1 and <= 240 };
    }
}
