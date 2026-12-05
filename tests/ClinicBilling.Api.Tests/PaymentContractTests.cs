using System.Text.Json;
using ClinicBilling.Api.Billing;
using Xunit;

namespace ClinicBilling.Api.Tests;

public sealed class PaymentContractTests
{
    [Theory]
    [InlineData(" ref_00-9 ", "ref_00-9")]
    [InlineData("\tREF_00-9\n", "REF_00-9")]
    [InlineData(null, null)]
    [InlineData(" ", null)]
    [InlineData("inv/a", null)]
    [InlineData("pay 80", null)]
    [InlineData("Réf", null)]
    [InlineData("PAY-۷۵", null)]
    public void ReferencesRetainCaseAndAcceptOnlyTheSupportedAlphabet(string? input, string? expected)
        => Assert.Equal(expected, PaymentInput.NormalizeReference(input));

    [Fact]
    public void ReferenceLengthIsCheckedAfterTrimming()
    {
        var maximum = new string('x', 64);
        Assert.Equal(maximum, PaymentInput.NormalizeReference(" " + maximum));
        Assert.Null(PaymentInput.NormalizeReference(maximum + "x"));
    }

    [Theory]
    [InlineData(1, null, true)]
    [InlineData(8000, " INV-080-A ", true)]
    [InlineData(int.MaxValue, "INV-100", true)]
    [InlineData(0, "INV-100", false)]
    [InlineData(-1, null, false)]
    [InlineData(7500, "", false)]
    [InlineData(7500, "   ", false)]
    public void ImportDistinguishesMissingInvoicesAndMalformedReferences(
        int amount, string? invoice, bool valid)
    {
        var request = new ImportPaymentRequest(" PAY-a ", amount, invoice);
        Assert.Equal(valid, request.TryNormalize(out var normalized));
        if (valid)
            Assert.Equal(new ImportPaymentRequest("PAY-a", amount, invoice?.Trim()), normalized);
    }

    [Theory]
    [InlineData("\"8000\"")]
    [InlineData("80.50")]
    [InlineData("8e3")]
    [InlineData("2147483648")]
    [InlineData("null")]
    public void ImportRejectsNonIntegerJsonCents(string jsonValue)
    {
        var json = $$"""{"providerReference":"PAY-a","amountCents":{{jsonValue}}}""";
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<ImportPaymentRequest>(json, JsonSerializerOptions.Web));
    }

    [Fact]
    public void MatchRequiresAnInvoiceAndATrimmedReasonThatFitsStorage()
    {
        var maximum = new string('x', 240);
        var request = new MatchPaymentRequest(" INV-075-B ", maximum + " ");
        Assert.True(request.TryNormalize(out var normalized));
        Assert.Equal(new MatchPaymentRequest("INV-075-B", maximum), normalized);
        Assert.False((request with { Reason = maximum + "x" }).TryNormalize(out _));
        Assert.False((request with { Reason = "  " }).TryNormalize(out _));
        Assert.False((request with { InvoiceReference = null }).TryNormalize(out _));
    }

    [Fact]
    public void MatchRequestDoesNotAcceptClientAttributionOrDecisionTime()
    {
        const string json = """
            {"invoiceReference":"INV-075-B","reason":"Verified receipt",
             "actor":{"staffId":"forged-staff","displayName":"Forged person"},
             "actorId":"forged-staff","actorDisplayName":"Forged person",
             "matchedAtUtc":"2000-01-01T00:00:00Z"}
            """;

        var request = JsonSerializer.Deserialize<MatchPaymentRequest>(json, JsonSerializerOptions.Web);

        Assert.Equal(new MatchPaymentRequest("INV-075-B", "Verified receipt"), request);
        using var serialized = JsonDocument.Parse(JsonSerializer.Serialize(request, JsonSerializerOptions.Web));
        Assert.Equal(new[] { "invoiceReference", "reason" },
            serialized.RootElement.EnumerateObject().Select(field => field.Name));
    }
}
