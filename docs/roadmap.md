# First billing milestone

A receptionist imports fictional payment records and sees the correct outstanding balance, even if the provider sends the same record twice. The workbench implements the five scenarios below using SQL Server and the same-origin billing API. The [payment contract](payment-import.md) describes the request fields, HTTP outcomes and concurrency guarantees.

## Acceptance examples

| Input | Expected result |
| --- | --- |
| A CAD 80 invoice and a CAD 80 payment with a unique provider reference | The invoice shows CAD 0 outstanding. |
| The same provider reference and payment payload arrive again | One payment exists and the balance remains CAD 0. |
| Two different provider references each record CAD 80 against their respective invoices | Both payments survive even though their amount matches. |
| A CAD 100 invoice receives CAD 60 | The outstanding balance is CAD 40. |
| A payment for CAD 75 arrives without an invoice reference and two invoices have that balance | Keep the money unmatched until a staff member selects an invoice and records the reason. |

## Current milestone: staff-attributed matching

Give each fictional staff member an individual sign-in and record who matched each payment, when they matched it and the reason they supplied. Receptionists can read, import and match; reviewers can read balances and saved matching evidence. Anonymous requests receive HTTP 401 and reviewer writes receive HTTP 403, with no changes to payments, balances or attribution.

The [staff access milestone](staff-access.md) defines the permission matrix, one complete receptionist-to-reviewer scenario, migration compatibility and verification ownership. Preserve all five billing examples above. Quality must add at least one passing live browser-to-SQL Server scenario for a staff-attributed match and an unauthorized attempt that leaves state unchanged; run 0012 recorded zero such scenarios.

Reporting, account administration and deployment remain later milestones.
