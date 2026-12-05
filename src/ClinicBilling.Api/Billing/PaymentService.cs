using System.Data;
using ClinicBilling.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ClinicBilling.Api.Billing;

internal sealed class PaymentService(ClinicBillingDbContext database)
{
    public Task<List<InvoiceView>> ListInvoicesAsync(CancellationToken ct) =>
        database.Invoices.AsNoTracking().OrderBy(invoice => invoice.InvoiceReference)
            .Select(invoice => new InvoiceView(invoice.InvoiceReference, invoice.TotalCents,
                invoice.OutstandingCents)).ToListAsync(ct);

    public Task<List<PaymentView>> ListPaymentsAsync(CancellationToken ct) =>
        PaymentViews(database.Payments).ToListAsync(ct);

    public Task<PaymentAuditView?> GetAuditAsync(string providerReference, CancellationToken ct) =>
        (from payment in database.Payments.AsNoTracking()
         where payment.ProviderReference == providerReference
         join audit in database.MatchAudits.AsNoTracking()
             on payment.ProviderReference equals audit.ProviderReference into decisions
         from audit in decisions.DefaultIfEmpty()
         select new PaymentAuditView(
             audit != null ? "attributed" : payment.MatchReason != null ? "legacy" : "not_manually_matched",
             audit == null ? null : new MatchAuditView(audit.ProviderReference, audit.InvoiceReference,
                 audit.ActorId, audit.ActorDisplayName, audit.MatchedAtUtc, audit.Reason)))
        .SingleOrDefaultAsync(ct);

    public async Task<PaymentResult> ImportAsync(string providerReference, int amountCents,
        string? invoiceReference, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        if (!await AcquireLockAsync("payment", providerReference, ct))
            return new(503, Code: "payment_busy");

        var existing = await database.Payments.FindAsync([providerReference], ct);
        if (existing != null)
        {
            if (existing.AmountCents != amountCents || existing.OriginalInvoiceReference != invoiceReference)
                return new(409, Code: "reference_conflict");

            return await CurrentResultAsync(providerReference, ct);
        }

        var payment = new Payment
        {
            ProviderReference = providerReference,
            AmountCents = amountCents,
            OriginalInvoiceReference = invoiceReference
        };
        return await SavePaymentAsync(transaction, payment, invoiceReference, null, null, ct);
    }

    public async Task<PaymentResult> MatchAsync(string providerReference, string invoiceReference,
        string reason, MatchActor actor, CancellationToken ct)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(ct);
        if (!await AcquireLockAsync("payment", providerReference, ct))
            return new(503, Code: "payment_busy");

        var payment = await database.Payments.FindAsync([providerReference], ct);
        if (payment == null)
            return new(404, Code: "payment_not_found");

        if (payment.InvoiceReference != null)
        {
            if (payment.InvoiceReference == invoiceReference && payment.MatchReason == reason)
                return await CurrentResultAsync(providerReference, ct);

            return new(409, Code: "already_matched");
        }

        return await SavePaymentAsync(transaction, payment, invoiceReference, reason, actor, ct);
    }

    private IQueryable<PaymentView> PaymentViews(IQueryable<Payment> payments) =>
        from payment in payments.AsNoTracking()
        join invoice in database.Invoices on payment.InvoiceReference equals invoice.InvoiceReference into matches
        from invoice in matches.DefaultIfEmpty()
        orderby payment.ProviderReference
        select new PaymentView(payment.ProviderReference, payment.AmountCents, payment.InvoiceReference,
            payment.InvoiceReference == null ? "unmatched" : "applied",
            invoice == null ? (int?)null : invoice.OutstandingCents);

    private async Task<PaymentResult> CurrentResultAsync(string providerReference, CancellationToken ct)
    {
        var payments = database.Payments.Where(payment => payment.ProviderReference == providerReference);
        var current = await PaymentViews(payments).SingleAsync(ct);
        return new(200, current);
    }

    private async Task<PaymentResult> SavePaymentAsync(IDbContextTransaction transaction, Payment payment,
        string? invoiceReference, string? reason, MatchActor? actor, CancellationToken ct)
    {
        int? outstanding = null;
        if (invoiceReference != null)
        {
            // Every writer obtains the payment lock before obtaining the invoice lock.
            if (!await AcquireLockAsync("invoice", invoiceReference, ct))
                return new(503, Code: "payment_busy");

            var invoice = await database.Invoices.FindAsync([invoiceReference], ct);
            if (invoice == null)
                return new(422, Code: "invoice_not_found");
            if (payment.AmountCents > invoice.OutstandingCents)
                return new(422, Code: "amount_exceeds_balance");

            invoice.OutstandingCents -= payment.AmountCents;
            outstanding = invoice.OutstandingCents;
            payment.InvoiceReference = invoiceReference;
            payment.MatchReason = reason;
        }

        var isImport = reason == null;
        if (isImport)
            database.Payments.Add(payment);
        else
        {
            // Allocation, balance and the first staff decision commit or roll back together.
            // Exact retries return earlier and never replace the original actor or timestamp.
            database.MatchAudits.Add(new MatchAudit
            {
                ProviderReference = payment.ProviderReference,
                InvoiceReference = invoiceReference!,
                ActorId = actor!.StaffId,
                ActorDisplayName = actor.DisplayName,
                MatchedAtUtc = DateTimeOffset.UtcNow,
                Reason = reason!
            });
        }

        await database.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(isImport ? 201 : 200,
            new PaymentView(payment.ProviderReference, payment.AmountCents, invoiceReference,
                invoiceReference == null ? "unmatched" : "applied", outstanding));
    }

    private async Task<bool> AcquireLockAsync(string resourceType, string reference, CancellationToken ct)
    {
        var resource = new SqlParameter("@resource", SqlDbType.NVarChar, 255)
        {
            Value = $"ClinicBilling:{resourceType}:{reference}"
        };
        var result = new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await database.Database.ExecuteSqlRawAsync(
            """
            EXEC @result = sys.sp_getapplock @Resource = @resource,
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000
            """, new[] { resource, result }, ct);
        return (int)result.Value >= 0;
    }
}
