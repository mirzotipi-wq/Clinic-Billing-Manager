using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ClinicBilling.Api.Billing;

internal static class PaymentEndpoints
{
    public static void MapPaymentEndpoints(this WebApplication app)
    {
        var databaseConfigured = HasConnectionString(app.Configuration.GetConnectionString("ClinicBilling"));
        var api = app.MapGroup("/api");

        api.MapGet("/invoices", (PaymentService service, CancellationToken ct) =>
            WithDatabase(async () => Results.Ok(await service.ListInvoicesAsync(ct))));

        api.MapGet("/payments", (PaymentService service, CancellationToken ct) =>
            WithDatabase(async () => Results.Ok(await service.ListPaymentsAsync(ct))));

        api.MapPost("/payments/import", (ImportPaymentRequest request, PaymentService service, CancellationToken ct) =>
        {
            if (!request.TryNormalize(out var input))
                return Task.FromResult(InvalidRequest());

            return WithDatabase(async () => ToHttp(await service.ImportAsync(
                input.ProviderReference!, input.AmountCents, input.InvoiceReference, ct)));
        }).WithMetadata(new RequestSizeLimitAttribute(16 * 1024));

        api.MapPost("/payments/{providerReference}/match",
            (string providerReference, MatchPaymentRequest request, PaymentService service, CancellationToken ct) =>
        {
            var provider = PaymentInput.NormalizeReference(providerReference);
            if (provider is null || !request.TryNormalize(out var input))
                return Task.FromResult(InvalidRequest());

            return WithDatabase(async () => ToHttp(await service.MatchAsync(
                provider, input.InvoiceReference!, input.Reason!, ct)));
        }).WithMetadata(new RequestSizeLimitAttribute(16 * 1024));

        async Task<IResult> WithDatabase(Func<Task<IResult>> action)
        {
            if (!databaseConfigured)
                return DatabaseUnavailable();

            try
            {
                return await action();
            }
            catch (Exception error) when (IsConnectionFailure(error))
            {
                return DatabaseUnavailable();
            }
        }
    }

    private static bool HasConnectionString(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            return false;
        try
        {
            return new SqlConnectionStringBuilder(connectionString).DataSource.Length > 0;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool IsConnectionFailure(Exception error)
    {
        // EF can wrap provider errors when executing a query or saving a transaction.
        while (error is DbUpdateException or InvalidOperationException && error.InnerException is not null)
            error = error.InnerException;

        return error is SqlException sql && (sql.IsTransient || sql.Number is
            -2 or -1 or 0 or 2 or 20 or 26 or 40 or 53 or 64 or 121 or 233 or 258
            or 4060 or 18456 or 10053 or 10054 or 10060 or 10061 or 11001);
    }

    private static IResult ToHttp(PaymentResult result) => result.Code is null
        ? Results.Json(result.Payment, statusCode: result.StatusCode)
        : Results.Json(new { code = result.Code }, statusCode: result.StatusCode);

    private static IResult InvalidRequest() => Results.BadRequest(new { code = "invalid_request" });
    private static IResult DatabaseUnavailable() =>
        Results.Json(new { code = "database_unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
}
