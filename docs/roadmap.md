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

## Next milestone

Give a staff member an individual sign-in and record who matched each payment, when they matched it and the reason they supplied. Define the receptionist and reviewer permissions before extending the demo to more than one user. Reporting and deployment remain later milestones.
