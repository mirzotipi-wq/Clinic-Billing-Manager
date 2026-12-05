# First billing milestone

A receptionist imports fictional payment records and sees the correct outstanding balance, even if the provider sends the same record twice. Run 0001 establishes the development infrastructure. Its successor starts the architecture work for this first billing milestone.

## Acceptance examples

| Input | Expected result |
| --- | --- |
| A CAD 80 invoice and a CAD 80 payment with a unique provider reference | The invoice shows CAD 0 outstanding. |
| The same provider reference and payment payload arrive again | One payment exists and the balance remains CAD 0. |
| Two different provider references each record CAD 80 against their respective invoices | Both payments survive even though their amount matches. |
| A CAD 100 invoice receives CAD 60 | The outstanding balance is CAD 40. |
| A payment for CAD 75 arrives without an invoice reference and two invoices have that balance | Keep the money unmatched until a staff member selects an invoice and records the reason. |

The architecture agent should define the narrowest end-to-end slice, record identifier rules and determine how a conflicting duplicate is surfaced. Use fictional data. Future milestones can extend the same workflow with role-based access through ASP.NET Core Identity, audit history, reporting and Azure deployment.
