# Staff access implementation contract

This implements the [staff matching outcome](staff-access.md) on the existing single-clinic, fictional-data stack. The existing invoice and payment response shapes remain unchanged. Account administration, password recovery and production identity deployment are later work.

## Ownership

| Area | Owner and files |
| --- | --- |
| Schema and upgrade | Data: `Data/StaffUser.cs`, `Data/MatchAudit.cs`, `Data/ClinicBillingDbContext.cs`, a new migration and model snapshot; migration tests |
| Atomic matching and history projection | Billing: `Billing/PaymentService.cs` and `Billing/PaymentContracts.cs` |
| Authenticated import regression | Integrations: `tests/integration/payment_smoke.py` and import/replay evidence |
| Authentication and HTTP boundary | API: new `Auth/` files, `Billing/PaymentEndpoints.cs`, HTTP tests |
| Application wiring | Root coordinator: `Program.cs`; coordinate service, middleware and endpoint extension names with API before editing |
| Sign-in, role-aware workbench and history | Frontend: `web/src/` and browser fixtures |
| Keyboard, narrow viewport and session recovery | Accessibility: targeted UI improvements and browser cases after frontend handoff |
| Independent denial and privacy review | Security: review authentication, authorization, antiforgery, responses and logging; targeted regression fixes |
| Live acceptance and release path | Quality and delivery: real sign-in/browser/SQL evidence, Compose, CI and README |

The canonical handoff chain controls edit authorization. Parallel contributors must be named in the current owner's plan and use disjoint files.

## Storage

Use `StaffUser` and `MatchAudit` entities. Lengths are maximum lengths; required strings cannot be blank. Roles are the exact lowercase values `receptionist` and `reviewer`.

| StaffUser property | Storage and meaning |
| --- | --- |
| `Id` | Required stable string, 64 characters, primary key; never derived from a submitted actor field |
| `Username` | Required string, 64 characters; displayed login identifier |
| `NormalizedUsername` | Required invariant-uppercase username, 64 characters, unique; trim and uppercase the submitted username for lookup |
| `DisplayName` | Required string, 100 characters |
| `Role` | Required string, 32 characters; SQL constraint permits only the two defined roles |
| `PasswordHash` | Required string, 512 characters; ASP.NET Core `PasswordHasher<StaffUser>` output; never returned |
| `Enabled` | Boolean; disabled accounts cannot sign in or keep a valid session |

| MatchAudit property | Storage and meaning |
| --- | --- |
| `ProviderReference` | Primary key and FK to `Payment.ProviderReference`; exactly one decision per manually matched payment |
| `InvoiceReference` | Required FK to the selected invoice, same binary comparison and 64-character reference representation as billing |
| `ActorId` | Required FK to `StaffUser.Id` |
| `ActorDisplayName` | Required 100-character snapshot of the name at the time of the decision |
| `MatchedAtUtc` | Required `DateTimeOffset`, persisted as SQL Server `datetimeoffset(7)`; server UTC clock |
| `Reason` | Required string, at most 240 characters, trimmed and nonblank |

Foreign keys use no cascade deletion. Match audits are append-only through the application: reject modified or deleted tracked audit entities in both synchronous and asynchronous save paths. There is no audit editing endpoint. This is application immutability, not a claim that a database administrator cannot change data.

The migration adds tables and constraints without rewriting invoices or payments. Keep the initial migration's target model frozen and provide a frozen target model for the new migration. A snapshot comparison must show no pending model changes. Do not seed password hashes or credentials in a migration. Existing manual matches keep their original reason and balances but receive no invented audit row.

## Development account bootstrap

Bootstrap is permitted only when `ASPNETCORE_ENVIRONMENT=Development` and `StaffBootstrap:Enabled=true`. Otherwise it creates no accounts. Enabling it outside Development must fail clearly rather than silently provisioning demo accounts.

| Configuration key | Purpose |
| --- | --- |
| `StaffBootstrap:Enabled` | Explicit opt-in; environment spelling `StaffBootstrap__Enabled` |
| `StaffBootstrap:ReceptionistPassword` | Secret supplied locally for initial receptionist creation |
| `StaffBootstrap:ReviewerPassword` | Separate secret supplied locally for initial reviewer creation |

Create these fixed fictional identities, with two distinct configured passwords of at least 12 characters:

| ID | Username | Display name | Role |
| --- | --- | --- | --- |
| `staff-receptionist` | `receptionist.demo` | Alex Receptionist | `receptionist` |
| `staff-reviewer` | `reviewer.demo` | Riley Reviewer | `reviewer` |

Use the framework password hasher; never compare plaintext stored passwords. Bootstrap runs after migrations. Create missing identities only. Do not reset hashes, roles, names or enabled state on repeated startup, and do not overwrite a conflicting existing identity. A conflicting username/ID requires explicit correction. Configure disposable development secrets outside git; Compose and CI generate or read them without logging them. Restarting with a different environment password does not change an existing account's password.

## Session and request protection

Use ASP.NET Core cookie authentication and authorization policies, not client-supplied identity headers. The session cookie is `ClinicBilling.Session`, `HttpOnly`, `SameSite=Strict`, path `/`, without a domain, nonpersistent, with a 30-minute absolute lifetime and no sliding extension. Require `Secure` outside Development; local loopback HTTP is allowed only in Development. Document that this local demo is not a production identity configuration.

Claims include stable name identifier, display name, username and role. Validate the current database account on cookie use: reject missing, disabled or role-changed accounts; do not trust a stale privileged claim. A database lookup failure must not grant access. Cookie challenges and denials return JSON HTTP 401/403, never a redirect to an HTML login page. Public health remains usable when the database is unavailable.

Use the framework antiforgery service with a separate HttpOnly antiforgery cookie and request header `X-CSRF-TOKEN`. The browser stores the returned request token only in memory. Validate a token for login, logout, payment import and payment matching. Fetch a new token after login and logout because the authenticated identity changes. No CORS policy enables cross-origin billing requests. Do not put passwords, tokens or session cookies in URLs, local storage or routine logs.

The order for protected writes is authentication, role authorization, antiforgery, request/domain validation, then database mutation. Anonymous requests receive 401 and a reviewer write receives 403 even when no antiforgery header is supplied. Authenticated permitted writes with a missing/invalid token receive HTTP 400 `invalid_csrf_token` and leave state unchanged. Login uses the anonymous antiforgery token before verifying credentials.

Apply a bounded login rate limit, initially five attempts per minute per remote address with no queue. Return HTTP 429 `too_many_attempts`. The loopback Compose proxy may share one address for the local demo; public proxy forwarding and a production login policy require a separate deployment review.

Sessions use the framework data-protection mechanism. The development Compose API may invalidate sessions after container replacement; the UI must recover by asking for sign-in. Do not promise session survival across API/container restarts unless a protected key-persistence configuration and its behavior have actually been verified.

## Authentication HTTP contract

Every response carrying session or billing data uses `Cache-Control: no-store`. Successful staff identity is `{id,username,displayName,role}` and never contains a password hash.

| Request | Body and access | Result |
| --- | --- | --- |
| `GET /api/auth/csrf` | Anonymous or signed in | 200 `{token}` and framework antiforgery cookie |
| `POST /api/auth/login` | JSON `{username,password}`, valid antiforgery token | 200 `{staff}` plus session cookie |
| `GET /api/auth/session` | Authenticated | 200 `{staff}`; otherwise 401 `{code:"authentication_required"}` |
| `POST /api/auth/logout` | Authenticated with valid antiforgery token | 204, clear session cookie |

Trim the username, but do not trim or normalize the password. Bound username/password request lengths before hashing; use at most 64 username characters and 1024 password characters. Missing, disabled and wrong-password accounts all receive HTTP 401 `{code:"invalid_credentials"}`. Reject malformed inputs with 400 `invalid_request`. Use a dummy hash verification for unknown users so that a missing account does not skip the expensive verification step. Login failure does not return account existence, role, hash or database details. A missing/unavailable configured database returns 503 `database_unavailable` where a database operation is required.

Login requires JSON and the existing small request-body limit. Logout and billing writes require the token even though the session cookie is SameSite Strict. Sign-out removes the visible workbench records immediately; an expired or rejected session also clears those records before presenting sign-in.

## Billing authorization and audit read

All invoice/payment/audit GETs require either staff role. Import and match require `receptionist`. Keep both existing POST request bodies and `PaymentView` unchanged. The server obtains `MatchActor(StaffId, DisplayName)` from the validated principal and passes it to:

```csharp
MatchAsync(providerReference, invoiceReference, reason, actor, cancellationToken)
```

There is no actor or timestamp input on the public match request. A client-supplied extra actor field must never change attribution. Payment error codes and monetary behavior remain the same after access checks.

Add `GET /api/payments/{providerReference}/audit`, protected for both staff roles. Invalid reference is 400 `invalid_request`; missing payment is 404 `payment_not_found`; unavailable database is 503 `database_unavailable`. The result is:

```json
{
  "status": "attributed",
  "audit": {
    "providerReference": "STAFF-075",
    "invoiceReference": "INV-075-B",
    "actorId": "staff-receptionist",
    "actorDisplayName": "Alex Receptionist",
    "matchedAtUtc": "2026-12-05T00:00:00+00:00",
    "reason": "Fictional receipt confirms invoice B"
  }
}
```

The timestamp above is a format example, not fixture data. The service chooses status as follows:

| Stored state | Response |
| --- | --- |
| MatchAudit exists | `attributed`, with its immutable fields |
| Existing payment has a manual `MatchReason` but no audit row | `legacy`, `audit:null` |
| Unmatched payment or provider-directed allocation | `not_manually_matched`, `audit:null` |

The workbench's **View match history** action associates this detail with its payment. Show all attribution fields for a recorded decision, an explicit legacy-unattributed message for `legacy`, and a clear absence-of-manual-match message for `not_manually_matched`. Display timestamp with a visible timezone. Reviewer mode presents records and history with an explanation of read-only access; it provides no import/match controls.

## Atomic matching and retries

Preserve the existing payment-lock then invoice-lock ordering. For a new manual match, validate the requested payment/invoice and balance, decrement the invoice balance, set the payment allocation/reason, add one audit row with the authenticated actor and server UTC timestamp, and save/commit in the same transaction. Failed validation or a failed save rolls back everything.

The existing exact-match early return occurs before any new audit insertion or timestamp assignment. A retry with the same invoice and reason returns the current payment and the original audit, including when a different permitted staff member retries. A changed invoice or reason returns `already_matched` with HTTP 409. Replaying the original import likewise preserves its original payload comparison and the original attribution. An old legacy match retried identically remains legacy; a retry must not manufacture a historical actor.

Trace an allowed request: Alex's session is revalidated; the receptionist policy and antiforgery checks pass; the server constructs Alex's actor; the match service commits invoice, payment and Alex's audit atomically; a subsequent protected audit read returns that decision. Trace a denied request: Riley's valid session fails the receptionist policy; HTTP 403 is returned before payment service execution; payment, invoice and audit state are unchanged.

## Required evidence

1. Generate/apply the additive migration on a clean database and a database with an existing manual match; preserve original balances/reason and demonstrate the legacy response.
2. Run real cookie sign-in/session/sign-out, invalid credentials, expiration/rejection, anonymous 401, reviewer 403 and permitted-write antiforgery rejection. Check response cookies, no redirects and no credential/hash leakage.
3. Preserve every existing billing acceptance, concurrent import/allocation and restart case after signing the test client in legitimately. Unit tests may use a clearly scoped test authentication fixture to isolate request-validation behavior; the delivered application must have no bypass.
4. In Chromium against SQL Server, sign in as the receptionist, import and match, inspect actor/time/reason, replay unchanged, then sign in as reviewer and inspect the persisted decision. A direct denied write must leave balances and history unchanged.
5. Repeat sign-in and history review with keyboard navigation at 320 pixels. Exercise invalid credentials and an expired session without a stale successful workbench.

Quality owns the run0012 measure: at least one passing live staff-attribution scenario, up from zero, while all five original billing outcomes remain green.
