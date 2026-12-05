# Clinic Billing Manager

Clinic Billing Manager is a portfolio project for the clinic receptionist who needs to know which invoices are paid, partially paid or still awaiting a match. Development uses fictional clinic, invoice and payment data.

**Current milestone:** the repository has a runnable React workbench, an ASP.NET Core API with liveness and SQL Server readiness checks, and a recorded 12-role development workflow. The first billing milestone is a repeatable payment import. See the [development roadmap](docs/roadmap.md).

## Run the development stack

From a clone on a machine with Docker Compose v2 and a Linux x86-64 container environment supported by the SQL Server image, run the following commands in a POSIX shell. They generate a local password and persist it in the ignored `.env` file. Run the password command only on first setup so the existing database volume keeps its credentials.

```sh
test -e .env || (umask 077 && python3 -c 'import secrets; print("CLINIC_SQL_PASSWORD=Dev1_" + secrets.token_hex(24))' > .env)
docker compose up --build -d
```

Open **http://localhost:5173**. The web workbench reads `/api/health` through the same origin. Open **http://localhost:5173/api/ready** for the API's SQL Server readiness result. The database initialization job creates the development database before the API starts. Run `docker compose down` to stop the stack and retain its data. The Compose database administrator and locally trusted SQL certificate are scoped to this loopback-only development setup.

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

Vite serves the web client at **http://localhost:5173** and forwards API calls to **http://127.0.0.1:5050**. You can work on these two processes without SQL Server. For database-backed work, configure `ConnectionStrings__ClinicBilling` with a connection string to an existing development database. Keep credentials outside git.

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

On Linux, Playwright may need `npx playwright install --with-deps chromium`. GitHub Actions checks the handoff chain, API tests, web build, browser scenarios and a Compose smoke test that reaches SQL Server through the web origin. See [Development checks](.github/workflows/ci.yml).

## Work with the agents

Open [AGENTS.md](AGENTS.md) or run `python3 tools/agentflow.py next` to get the exact assignment for the next agent. The [role roster](agents/roles.json) defines the 12 responsibilities and the [run history](agents/runs) contains the committed before and after records. The [contributor guide](CONTRIBUTING.md) covers development and review.
