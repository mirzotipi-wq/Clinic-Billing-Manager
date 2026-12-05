# Importing a fictional CAD payment

The development workbench imports one payment at a time from one fictional provider. A receptionist can apply the payment to an invoice on import, or leave it unmatched and allocate it later. The provider reference identifies the payment across retries. Two transfers of the same amount can settle two different invoices.

## HTTP contract

All paths are relative to the web origin. The client sends JSON for both POST requests. Amounts and balances are whole Canadian cents. For example, CAD 80.00 is `8000`. A payment amount must be a JSON integer from 1 through 2,147,483,647. Display formatting belongs to the client.

Billing reads require an authenticated receptionist or reviewer session. Both POSTs require the receptionist role and an identity-bound `X-CSRF-TOKEN`; the browser obtains a fresh token after sign-in. The API checks authentication and role permission before request protection or payment validation. Responses containing staff or billing data use `Cache-Control: no-store`. See the [staff session and request-protection contract](staff-access-architecture.md#authentication-http-contract) for sign-in, token and sign-out endpoints.

| Request | Inputs | Successful result |
| --- | --- | --- |
| `GET /api/invoices` | None | 200, an array of `{invoiceReference,totalCents,outstandingCents}` |
| `GET /api/payments` | None | 200, an array of payment records |
| `GET /api/payments/{providerReference}/audit` | Valid provider reference; either staff role | 200, an attributed, legacy or not-manually-matched history result; [audit response fields](staff-access-architecture.md#billing-authorization-and-audit-read) |
| `POST /api/payments/import` | `{providerReference,amountCents,invoiceReference}` | 201 for a new payment, 200 for replay of the original input |
| `POST /api/payments/{providerReference}/match` | `{invoiceReference,reason}` | 200 after allocating an unmatched payment to the selected invoice |

A payment record includes `providerReference`, `amountCents`, `invoiceReference`, `status` and `outstandingCents`. The two POSTs return the resulting record. An applied payment has status `applied`, the allocated invoice reference and that invoice's current balance. An unmatched payment has status `unmatched` and null values for the invoice and balance. A replay returns the current record. One payment can settle all or part of one invoice.

Trim surrounding whitespace in references. The resulting identifier must contain 1 to 64 ASCII letters, digits, hyphens or underscores. Compare normalized references case-sensitively, both in memory and in the database. Omitting the invoice reference or supplying JSON null on import leaves the payment unmatched. A supplied empty or malformed reference is invalid. Matching requires an explicit invoice reference and a reason containing 1 to 240 characters after trimming.

| Condition | HTTP result | Effect |
| --- | --- | --- |
| No valid staff session | 401 `authentication_required` | Return no billing data and make no change |
| Reviewer attempts an import or match | 403 `access_denied` | Preserve payment, balances and matching evidence |
| Receptionist write has a missing or invalid request token | 400 `invalid_csrf_token` | Preserve state; obtain a fresh token before explicit resubmission |
| Invalid request fields | 400 | Reject the request |
| Same provider reference, different original invoice or amount | 409 | Preserve the original record and both balances |
| Explicit invoice reference is unknown | 422 | Reject the allocation without recording a new payment |
| Amount exceeds the selected invoice's current balance | 422 | Preserve the balance and prior payment state |
| An applied payment is submitted for a different match | 409 | Keep the original allocation and its reason |

Domain errors return a JSON object with a `code` string. The workbench can refresh lists through the GET endpoints after a successful write or an uncertain network outcome.

A successful manual match records the actor established by the authenticated server session, a UTC time and the trimmed reason. The public request body cannot choose the actor or time. The protected audit endpoint reports `attributed` when that decision is present, `legacy` for an older reason-only match, and `not_manually_matched` for an unmatched payment or provider-directed allocation. An absent payment returns 404 `payment_not_found`; invalid references return 400 `invalid_request`.

## Storage and concurrency

Use SQL Server keys for invoice references and provider references, with case-sensitive comparison for both. Store the invoice total and positive payment amounts as integers. Preserve the original import invoice reference separately from the current allocated invoice. Initially the two agree when the provider supplies an invoice. Manual matching changes the allocation and records its reason. Retrying an import always compares the original normalized invoice reference and amount, even after a manual match.

Allocation and payment insertion must commit atomically. Serialize requests affecting the same provider reference and the same invoice, or use equivalent conditional writes with transaction retries. SQL uniqueness is the final guard against duplicate payment rows. Exactly one concurrent request may claim the last cents on an invoice. Check for an existing import before validating the balance for a new payment, so replaying a full settlement still succeeds. Keep balances between zero and the invoice total. Failed writes leave the previous state intact.

For a manual match, the allocation, balance deduction and original staff audit commit in the same transaction. Exact match retries and original-import replay retain the first actor, timestamp and reason, including a retry by another receptionist. Legacy matches remain legacy on retry. See the [hosted delivery evidence](verification-staff-access.md) for the observed concurrency, upgrade and rollback results.

## Acceptance walk-through

Start each independent case from its fixture state.

| Action | Expected state |
| --- | --- |
| Import PAY-A for 8000 against INV-080-A, total 8000 | One applied payment, outstanding 0 |
| Submit the identical PAY-A again, including simultaneously | One accepted creation and a replay, one row for PAY-A, outstanding 0 |
| Reuse PAY-A with a different amount or original invoice | HTTP 409, the saved payment and balances retain their previous values |
| Import PAY-B for 8000 against INV-080-B after PAY-A | Both PAY-A and PAY-B exist and each invoice is settled |
| Import PAY-C for 6000 against INV-100, total 10000 | Outstanding 4000 |
| Import PAY-D for 7500 with no invoice while INV-075-A and INV-075-B each have 7500 outstanding | One unmatched payment, both invoices still have 7500 outstanding |
| Match PAY-D to INV-075-B with a reason, then replay its original import with a null invoice | One applied payment on INV-075-B, balance 0, saved reason retained, INV-075-A still has 7500 outstanding |

The data handoff starts with a repeatable SQL Server schema upgrade, unique reference keys, foreign keys for invoice links and positive amount checks. Verify the five fictional starting balances after a fresh installation and a repeated startup. Exercise a duplicate provider reference, a case-distinct reference, an invalid invoice and a failed allocation. Use the HTTP entry points to verify that concurrent sessions preserve the same payment counts and balances as serial execution.
