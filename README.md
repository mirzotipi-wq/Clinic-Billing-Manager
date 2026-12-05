# Clinic Billing Manager

Clinic Billing Manager is a portfolio project for the clinic receptionist who needs to know which invoices are paid, partially paid or still awaiting a match. Development uses fictional clinic, invoice and payment data.

The payment workbench records fictional CAD payments in SQL Server. A receptionist can apply a payment to an invoice, see its remaining balance, or leave the money unmatched until staff select an invoice and record a reason. Replaying the same provider record returns the existing payment. Reusing its reference with different details reports a conflict.

This is a single-clinic, local development app for fictional data. Staff sign-in, permissions and audit history are future milestones. See the [billing contract](docs/payment-import.md) and [roadmap](docs/roadmap.md).

## Run the development stack

From a clone on a machine with Docker Compose v2 and a Linux x86-64 container environment supported by the SQL Server image, run the following commands in a POSIX shell. They generate a local password and persist it in the ignored `.env` file. Run the password command only on first setup so the existing database volume keeps its credentials.

```sh
test -e .env || (umask 077 && python3 -c 'import secrets; print("CLINIC_SQL_PASSWORD=Dev1_" + secrets.token_hex(24))' > .env)
docker compose up --build -d
```

Open **http://localhost:5173**. Compose creates the development database and applies the EF Core migration, which adds five fictional invoices. To stop the stack and keep your payments, run `docker compose down`. The services publish only to the loopback interface.

### Try a payment on a fresh database

1. Enter `DEMO-060` as the provider reference and `60.00` as the amount. Select `INV-100` and click **Import payment**. Its outstanding balance drops from **$100.00 to $40.00**.
2. Click **Import payment** again with the same inputs. The workbench reports **Already imported**. The register still has one payment and the invoice still shows **$40.00**.
3. Enter `DEMO-075` and `75.00`, select **Leave unmatched**, and import it. In the payment register, choose **Match**, select `INV-075-B`, enter a fictional reason, and confirm. That invoice now shows **$0.00**. The other $75 invoice keeps its original balance.

Open **http://localhost:5173/health** for service health or **http://localhost:5173/api/ready** for database readiness.

### Edit with hot reload

Use the .NET SDK selected by `global.json`, Node.js 24 and npm. Run these commands in separate terminals from the repository root.

```sh
dotnet run --project src/ClinicBilling.Api
```

```sh
cd web
npm ci
npm run dev
```

Vite serves the web client at **http://localhost:5173** and forwards API calls to **http://127.0.0.1:5050**. You can work on these two processes without SQL Server. For billing, configure `ConnectionStrings__ClinicBilling` with a connection string to a dedicated fictional development database and set `Billing__MigrateOnStartup=true` to apply the migration at startup. Keep credentials outside git.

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

On Linux, Playwright may need `npx playwright install --with-deps chromium`. GitHub Actions builds both applications, checks the handoff history, and runs the browser and API tests. Its disposable Compose job exercises concurrent payments against SQL Server, restarts the API, reads the stored balances, and runs a Chromium import and manual match against the same database. See [Development checks](.github/workflows/ci.yml).

## Work with the agents

Open [AGENTS.md](AGENTS.md) or run `python3 tools/agentflow.py next` to get the exact assignment for the next agent. The [role roster](agents/roles.json) defines the 12 responsibilities and the [run history](agents/runs) contains the committed before and after records. The [contributor guide](CONTRIBUTING.md) covers development and review.
