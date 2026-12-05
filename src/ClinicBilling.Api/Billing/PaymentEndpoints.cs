using System.Security.Claims;
using ClinicBilling.Api.Auth;
using Microsoft.AspNetCore.Mvc;

namespace ClinicBilling.Api.Billing;

internal static class PaymentEndpoints
{
    public static void MapPaymentEndpoints(this WebApplication app)
    {
        var databaseConfigured = StaffDatabase.HasConnectionString(app.Configuration.GetConnectionString("ClinicBilling"));
        var api = app.MapGroup("/api").RequireAuthorization(StaffAccess.ReadPolicy);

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
        }).RequireAuthorization(StaffAccess.WritePolicy).RequireStaffAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(16 * 1024));

        api.MapPost("/payments/{providerReference}/match",
            (string providerReference, MatchPaymentRequest request, ClaimsPrincipal user,
                PaymentService service, CancellationToken ct) =>
        {
            var provider = PaymentInput.NormalizeReference(providerReference);
            if (provider is null || !request.TryNormalize(out var input))
                return Task.FromResult(InvalidRequest());

            return WithDatabase(async () => ToHttp(await service.MatchAsync(
                provider, input.InvoiceReference!, input.Reason!,
                new MatchActor(user.FindFirstValue(ClaimTypes.NameIdentifier)!, user.FindFirstValue(ClaimTypes.Name)!), ct)));
        }).RequireAuthorization(StaffAccess.WritePolicy).RequireStaffAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(16 * 1024));

        api.MapGet("/payments/{providerReference}/audit",
            (string providerReference, PaymentService service, CancellationToken ct) =>
        {
            var provider = PaymentInput.NormalizeReference(providerReference);
            if (provider is null) return Task.FromResult(InvalidRequest());
            return WithDatabase(async () =>
            {
                var audit = await service.GetAuditAsync(provider, ct);
                return audit is null
                    ? Results.NotFound(new { code = "payment_not_found" })
                    : Results.Ok(audit);
            });
        });

        async Task<IResult> WithDatabase(Func<Task<IResult>> action)
        {
            if (!databaseConfigured)
                return DatabaseUnavailable();

            try
            {
                return await action();
            }
            catch (Exception error) when (StaffDatabase.IsUnavailable(error))
            {
                return DatabaseUnavailable();
            }
        }
    }

    private static IResult ToHttp(PaymentResult result) => result.Code is null
        ? Results.Json(result.Payment, statusCode: result.StatusCode)
        : Results.Json(new { code = result.Code }, statusCode: result.StatusCode);

    private static IResult InvalidRequest() => Results.BadRequest(new { code = "invalid_request" });
    private static IResult DatabaseUnavailable() =>
        Results.Json(new { code = "database_unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
}
