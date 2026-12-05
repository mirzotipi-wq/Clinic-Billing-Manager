# Billing development roadmap

A receptionist imports fictional payment records and sees the correct outstanding balance, even if the provider sends the same record twice. The workbench implements the five scenarios below using SQL Server and the same-origin billing API. The [payment contract](payment-import.md) describes the request fields, HTTP outcomes and concurrency guarantees.

## Acceptance examples

| Input | Expected result |
| --- | --- |
| A CAD 80 invoice and a CAD 80 payment with a unique provider reference | The invoice shows CAD 0 outstanding. |
| The same provider reference and payment payload arrive again | One payment exists and the balance remains CAD 0. |
| Two different provider references each record CAD 80 against their respective invoices | Both payments survive even though their amount matches. |
| A CAD 100 invoice receives CAD 60 | The outstanding balance is CAD 40. |
| A payment for CAD 75 arrives without an invoice reference and two invoices have that balance | Keep the money unmatched until a staff member selects an invoice and records the reason. |

## Completed milestone: staff-attributed matching

Fictional staff sign in individually. Each new manual match records the server-established staff identity, UTC timestamp and reason in the same transaction as the payment allocation and balance change. Receptionists can read, import and match; reviewers can read balances and saved matching evidence. Anonymous requests receive HTTP 401 and reviewer writes receive HTTP 403, with no changes to payments, balances or attribution.

The [staff access milestone](staff-access.md) defines the permission matrix and receptionist-to-reviewer scenario. [Development checks run 47475533325](https://github.com/mirzotipi-wq/Clinic-Billing-Manager/actions/runs/47475533325) passed all four jobs, including the real SQL upgrade/rollback test and one real Chromium-to-SQL staff-attribution scenario. Replays and API restart preserved the original evidence; legacy matches retained their balances and reasons without an invented author. All five original billing outcomes remain passing. The [delivery evidence](verification-staff-access.md) identifies the tested revisions and separates mocked interaction checks from database execution.

This completes the improvement from run 0012: live staff-attribution acceptance scenarios increased from **zero to one passing scenario**, including a denied write that left billing and audit state unchanged. Keep that scenario and the real SQL upgrade/rollback gate in subsequent cycles.

## Next milestone: create an invoice and record a partial payment

A receptionist creates a fictional invoice in the workbench, records a partial payment against it, and a reviewer sees the resulting balance. Today invoices enter through the five migration fixtures; there is no invoice-creation endpoint or form. This is the next product assignment, not an implemented feature.

Use the existing single-clinic CAD model and staff permissions. Product should settle the minimum invoice fields and the retry/conflict behavior for a unique invoice reference before handing the contract to architecture.

| Acceptance example | Expected result |
| --- | --- |
| A receptionist creates `NEW-100` for CAD 100.00 through the workbench | One invoice is saved with CAD 100.00 outstanding and appears in the invoice list. |
| The receptionist records a new CAD 60.00 payment against `NEW-100` | The same invoice shows CAD 40.00 outstanding. |
| The page reloads, then staff sign out and sign in as a reviewer | The created invoice, payment and CAD 40.00 balance remain visible; the reviewer has read-only access. |
| An anonymous visitor or reviewer attempts invoice creation directly | HTTP 401 or 403 respectively; the stored invoice list and balances remain unchanged. |
| Invoice creation is retried or a reference is reused with conflicting details | The agreed retry/conflict contract prevents duplicate invoices and unintended changes to the original amount. |

**Measured improvement — owner `10-quality`:** increase live scenarios that begin with an invoice created through the workbench from **zero to at least one passing browser-to-SQL Server scenario**. The scenario must exercise creation, partial payment and reviewer inspection while retaining the original five billing outcomes, staff-attribution checks and SQL upgrade/rollback gate. This moves the acceptance path beyond fixture-only invoices.

Reporting, account administration, password recovery, real payment-provider connections and production deployment remain later milestones.
