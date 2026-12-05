# Clinic Billing Manager

Clinic Billing Manager is a portfolio project for the clinic receptionist who needs to know which invoices are paid, partially paid or still awaiting a match. Development uses fictional clinic, invoice and payment data.

The payment workbench records fictional CAD payments in SQL Server. Staff sign in individually. A receptionist can apply a payment to an invoice, see its remaining balance, or leave the money unmatched until they select an invoice and record a reason. A reviewer can inspect balances and matching evidence with read-only access.

Each manual match saves the staff identifier, name, UTC timestamp and reason in the same transaction as the balance change. Replaying an import or an identical match preserves the original decision. Reusing an import reference with different details reports a conflict. The API enforces permissions and request protection independently of the screen's controls.

This is a single-clinic, local development app for fictional data. Account administration, password recovery, production identity deployment and real payment-provider connections remain future work. See the [billing contract](docs/payment-import.md), [staff-access contract](docs/staff-access-architecture.md) and [roadmap](docs/roadmap.md).

## Run the development stack

From a clone on a machine with Python 3.11+, Docker Compose v2 and a Linux x86-64 container environment supported by the SQL Server image, run these commands from the repository root:

```sh
python3 tools/setup_dev.py
docker compose up --build -d
```

The setup command creates missing credentials in the ignored `.env` file with private file permissions. It preserves existing values and other configuration, so it is also the upgrade command for an earlier checkout that only has a SQL password. It does not print passwords. Open `.env` locally to obtain the two staff passwords:

| Username | Password entry in `.env` | Access |
| --- | --- | --- |
| `receptionist.demo` | `CLINIC_RECEPTIONIST_PASSWORD` | Alex Receptionist: read, import and match |
| `reviewer.demo` | `CLINIC_REVIEWER_PASSWORD` | Riley Reviewer: read balances and match history |

Open **http://localhost:5173** and sign in. Compose creates the development database, applies the migrations and creates the missing fictional staff accounts using hashed versions of the configured passwords. A fresh database receives five fictional invoices. The services publish only to the loopback interface. To stop them and keep your payments and accounts, run `docker compose down`.

**Keep the existing `.env` file with its database volume.** Setup never rotates a password. Account bootstrap creates missing identities only; changing a password in `.env` does not reset an existing account's stored password. There is no password-reset screen yet. Empty or duplicate credential entries make setup stop so that it cannot silently replace a password used by an existing database.

The Compose stack explicitly uses `Development` for local HTTP and fictional account bootstrap. Sessions expire after 30 minutes without a sliding extension. Signing out removes the visible billing records; an expired session asks for sign-in again. Replacing the API container can also invalidate a session because this demo does not configure durable session-key storage.

### Try a payment on a fresh database

1. Sign in as `receptionist.demo`. Enter `DEMO-060` as the provider reference and `60.00` as the amount. Select `INV-100` and click **Import payment**. Its outstanding balance drops from **$100.00 to $40.00**.
2. Click **Import payment** again with the same inputs. The workbench reports **Already imported**. The register still has one payment and the invoice still shows **$40.00**.
3. Enter `DEMO-075` and `75.00`, select **Leave unmatched**, and import it. In the payment register, choose **Match**, select `INV-075-B`, enter `Fictional receipt confirms invoice B`, and confirm. That invoice now shows **$0.00**. The other $75 invoice keeps its original balance.
4. Choose **View match history** for `DEMO-075`. It shows Alex Receptionist, staff ID `staff-receptionist`, the selected invoice, a UTC timestamp and the matching reason.
5. Sign out and sign in as `reviewer.demo`. Review the same history and balances. The reviewer has no import or match controls, and the API rejects direct reviewer writes with HTTP 403.

An upgrade preserves existing invoice balances, payment allocations and matching reasons. Matches made before staff attribution was introduced are labelled as legacy matches without a recorded staff identity or timestamp. The migration does not assign them a new author. Provider-directed allocations are also distinguished from manual staff decisions.

Open **http://localhost:5173/health** for service health or **http://localhost:5173/api/ready** for database readiness.

### Edit with hot reload

Use the .NET SDK selected by `global.json`, Node.js 24 and npm. For the complete workflow, run SQL Server in Compose and the API and web client locally. If the full Compose stack is already running, stop its API and web containers first to free their ports:

```sh
python3 tools/setup_dev.py
docker compose stop api web
docker compose up -d db db-init
```

In a POSIX shell, load the generated local configuration and start the API:

```sh
set -a
. ./.env
set +a
export ASPNETCORE_ENVIRONMENT=Development
export Billing__MigrateOnStartup=true
export StaffBootstrap__Enabled=true
export StaffBootstrap__ReceptionistPassword="$CLINIC_RECEPTIONIST_PASSWORD"
export StaffBootstrap__ReviewerPassword="$CLINIC_REVIEWER_PASSWORD"
export ConnectionStrings__ClinicBilling="Server=127.0.0.1,1433;Database=ClinicBilling;User ID=sa;Password=$CLINIC_SQL_PASSWORD;Encrypt=True;TrustServerCertificate=True"
dotnet run --project src/ClinicBilling.Api
```

Start the web client in another terminal:

```sh
cd web
npm ci
npm run dev
```

Vite serves the web client at **http://localhost:5173** and forwards API calls to **http://127.0.0.1:5050**. Without SQL Server, you can still run the unconfigured API and inspect public health and sign-in failure handling; staff sign-in and billing require the database. Bootstrap is allowed only in Development and requires two distinct configured passwords of at least 12 characters. Keep credentials outside git.

| Request | Response |
| --- | --- |
| `GET /api/health` | HTTP 200 and `{"status":"ok"}` when the API responds |
| `GET /api/ready` | HTTP 200 and `{"status":"ready"}` when the configured database is reachable |
| `GET /api/ready` | HTTP 503 with `unconfigured` or `unavailable` when the dependency needs attention |

## Verify a change

```sh
python3 tools/agentflow.py check
python3 -m unittest discover -s tests/workflow -v
dotnet test ClinicBilling.sln --configuration Release
cd web
npm ci
npm run build
npx playwright install chromium
npm run test:e2e
```

On Linux, Playwright may need `npx playwright install --with-deps chromium`. The normal browser suite uses fictional API fixtures to test interaction, access-state recovery and keyboard behavior. The API suite separately tests real cookie authentication, authorization and antiforgery behavior.

GitHub Actions builds both applications, checks the handoff history and setup helper, and runs the browser and API tests. Its disposable Compose job also:

- Upgrades an isolated SQL Server database containing a legacy manual match and checks preservation of its balances and reason.
- Exercises real staff sign-in, denied writes, concurrent imports and matches, actor-spoof rejection and original audit preservation.
- Restarts the API and compares the complete saved matching evidence with the pre-restart value.
- Signs in through Chromium, imports and matches a payment, then switches to the reviewer to inspect the same saved evidence.
- Checks routine service logs for payment details and configured passwords.

The SQL upgrade test is explicitly skipped without `CLINIC_UPGRADE_CONNECTION_STRING`; CI supplies it and creates a uniquely named disposable database. The Python smoke script and live browser suite expect disposable fixtures and must not be run against a database whose records you want to keep. See [Development checks](.github/workflows/ci.yml) for the exact commands and inspect the workflow result for execution evidence.

The completed staff-access milestone has [recorded delivery evidence](docs/verification-staff-access.md): all four hosted jobs passed, including 88 API tests, 14 mocked browser checks, 25 Python tests, one actual SQL upgrade test and one real browser-to-SQL staff workflow. That record identifies the tested revisions and distinguishes the ordinary API job's SQL skip from the dedicated database execution.

## Work with the agents

Open [AGENTS.md](AGENTS.md) or run `python3 tools/agentflow.py next` to get the exact assignment for the next agent. The [role roster](agents/roles.json) defines the 12 responsibilities and the [run history](agents/runs) contains the committed before and after records. The [contributor guide](CONTRIBUTING.md) covers development and review.
