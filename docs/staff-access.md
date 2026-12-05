# Staff access and attributed matching

## User outcome

A fictional receptionist signs in with their own staff identity, matches an unmatched payment to an invoice, and can later show who made that decision, when it happened and why. A fictional reviewer signs in separately to inspect the same balances and matching evidence without being able to change them.

This milestone extends the single-clinic development workbench. It does not add public registration, account administration, password recovery, external identity providers, real payment providers or multi-clinic access. Demo credentials must be supplied through local configuration rather than committed passwords. No real clinic or patient data belongs in the fixtures.

## Permissions

Permissions are enforced by the API. Hiding a button is helpful to the user but does not grant or deny access.

| Action | Anonymous visitor | Receptionist | Reviewer |
| --- | --- | --- | --- |
| Open the sign-in screen and public service health | Allowed | Allowed | Allowed |
| Sign in with configured individual credentials | Allowed | Allowed | Allowed |
| Read invoices and payments | HTTP 401 | Allowed | Allowed |
| Inspect saved matching attribution and reason | HTTP 401 | Allowed | Allowed |
| Import a payment, including replay | HTTP 401 | Allowed | HTTP 403 |
| Match an unmatched payment | HTTP 401 | Allowed | HTTP 403 |
| Sign out of the current session | No authenticated session remains | Allowed | Allowed |

Invalid credentials produce a generic sign-in failure without identifying whether an account exists. Authenticated sessions expire; after expiration the API requires sign-in again. Signing out clears the browser session and removes billing data from the visible workbench. Session secrets and passwords must not appear in response bodies, browser storage used by application code, source control or routine logs. Architecture must specify the cookie, cross-site request protection and local HTTP development behavior before implementation.

## Evidence saved by a manual match

Each newly accepted manual match saves the stable staff identifier established by the server's authenticated session, a human-readable staff name, a UTC timestamp and the trimmed matching reason. The browser cannot choose the actor or timestamp. The selected invoice, payment allocation, outstanding balance and attribution commit together: a rejected request or failed transaction leaves all of them unchanged.

The reviewer must be able to associate the saved evidence with the payment and selected invoice in the workbench. Attribution cannot be edited through the payment API. This milestone records the successful match decision; a general event history for all reads, denied attempts and account operations is outside its scope.

Replaying the original import after a match returns the current payment while preserving the original match evidence. Repeating the same match with the same invoice and reason also preserves that evidence; a later requester does not become the original actor. A different allocation or reason for an already matched payment retains the existing HTTP 409 behavior. Two competing requests must not create two successful match decisions or deduct a payment twice.

Existing payments survive the schema upgrade with their original references, reasons, allocation and balances. An old manual match with no recorded actor or timestamp is explicitly presented as legacy unattributed data; the migration must not invent a staff member or decision time. Provider-directed allocations made during import are distinct from manual matches and must not be presented as staff matching decisions.

## Acceptance scenario

Use a disposable database and fictional accounts for **Alex Receptionist** and **Riley Reviewer**. Their account identifiers and configured credentials are settled by architecture and documented in the development setup. Begin with the existing five invoice fixtures.

| Step | Observable result |
| --- | --- |
| Without a session, request invoices, payments or a match | HTTP 401 with no billing data; payment count, allocation, balances and match evidence remain unchanged. |
| Sign in as Riley Reviewer and read invoices and payments | Reads succeed, and the workbench clearly indicates read-only access. |
| As Riley, attempt a direct import or match request | HTTP 403; payment count, allocation, balances and match evidence remain unchanged. |
| Sign in as Alex Receptionist and import `STAFF-075` for 7500 cents with no invoice | One unmatched payment exists; both 7500-cent invoices keep their original balances. |
| Match `STAFF-075` to `INV-075-B` with reason `Fictional receipt confirms invoice B` | The selected invoice has zero outstanding, `INV-075-A` still has 7500 cents, and one saved match identifies Alex, a UTC time within the action interval and the exact trimmed reason. |
| Reload, sign out, then sign in as Riley | Riley can inspect the same saved attribution and balances; edit controls are unavailable and a direct write remains forbidden. |
| Replay the original import or identical match as an authorized receptionist | One payment and one original match decision remain, with the same actor, timestamp, reason and balances. |
| Restart the API and read the payment again | SQL Server retains the allocation and original match evidence. A fresh sign-in may be required according to the documented session-key policy. |
| Upgrade a database containing a pre-milestone manual match | Its original balances, allocation and reason remain intact; missing attribution is clearly described as legacy rather than assigned to a new user. |

The UI also supports keyboard sign-in and matching, labels invalid credentials and expired sessions clearly, and remains usable at a 320-pixel viewport. A failed sign-in or denied request must not leave a falsely signed-in view or a success message.

## Verification and ownership

All five original [billing acceptance examples](roadmap.md#acceptance-examples) and the existing duplicate, conflict, concurrency and restart checks remain required. Authenticated versions of those tests must exercise the actual authorization boundary rather than disabling it in the delivered application.

The quality role owns the improvement from run 0012: increase live staff-attribution scenarios exercised against SQL Server from **zero to at least one passing scenario**. That scenario must use real sign-in, perform an authorized match, inspect persisted attribution, and demonstrate that an unauthorized write changes neither billing state nor match evidence. Browser interaction with the real API and database is the release evidence; mocked UI checks provide additional usability coverage.

Architecture next settles the exact session and anti-forgery contract, configured account bootstrap behavior, API fields and storage representation. Data implements a compatible upgrade. Delivery supplies clean-start commands and CI evidence. The retrospective compares the promised outcomes with observed results and names any unmet requirement explicitly.
