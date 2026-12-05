# Staff-access delivery evidence

The staff-attributed matching milestone passed all four jobs in [Development checks run 47475533325](https://github.com/mirzotipi-wq/Clinic-Billing-Manager/actions/runs/47475533325). A receptionist signed in, imported and manually matched a fictional payment, and a separately signed-in reviewer inspected its saved actor, UTC timestamp and reason. Denied writes left the billing records and matching evidence unchanged.

## Verified revision

| Evidence | Value |
| --- | --- |
| Published source head | [`b7e86756ecf1583daa3ddd0fb19c80e9c7c2ebe4`](https://github.com/mirzotipi-wq/Clinic-Billing-Manager/commit/b7e86756ecf1583daa3ddd0fb19c80e9c7c2ebe4) |
| Pull-request merge revision used by CI | [`75700e190c2a4163c40b624f79d33ebf25fde955`](https://github.com/mirzotipi-wq/Clinic-Billing-Manager/commit/75700e190c2a4163c40b624f79d33ebf25fde955) |
| Git tree shared by both revisions | `c566bab4eba9a581465f130755e30856a09f6ba8` |
| Hosted workflow result | Completed, success; all four jobs passed |
| Quality and delivery records | [Run 0022](../agents/runs/0022/after.json) and [run 0023](../agents/runs/0023/after.json) |

Quality bound the reviewed tree to the hosted merge tree and inspected the job logs. Delivery independently reread the workflow result, job results, test summaries and both revision trees. The delivery documentation and commit-reference map add no changes to the verified application, tests, setup tooling, container configuration or CI workflow.

The [commit-reference map](commit-provenance.json) resolves local commit IDs cited in immutable agent records to their published GitHub commits. It covers this cycle through the delivery prework record. Publication preserved each commit's tree contents and the separate before-work commits; changed commit metadata produced different commit IDs.

## Observed checks

| Check | Actual result | Evidence and scope |
| --- | --- | --- |
| Handoff history and Python workflow/setup tests | Valid 22-run chain at the tested revision; **25 tests passed** | [Agent records and runner](https://github.com/mirzotipi-wq/Clinic-Billing-Manager/actions/runs/47475533325/job/145533961871), including credential preservation, repeated setup and private output |
| API build | **0 warnings, 0 errors** | [Build and test the API](https://github.com/mirzotipi-wq/Clinic-Billing-Manager/actions/runs/47475533325/job/145533962023) |
| API tests | **88 passed, 0 failed, 1 skipped** | Real cookie sessions, role checks, antiforgery, expiry, bootstrap, public probes, request contracts, audit projections and model checks |
| Web production build and mocked Chromium suite | Build passed; **14 tests passed** | [Build and test the web client](https://github.com/mirzotipi-wq/Clinic-Billing-Manager/actions/runs/47475533325/job/145533961989), including keyboard recovery and narrow-screen readability |
| Real SQL Server upgrade and transaction test | **1 passed, 0 failed, 0 skipped** | [Web to SQL Server smoke test](https://github.com/mirzotipi-wq/Clinic-Billing-Manager/actions/runs/47475533325/job/145533962048), using a separate, uniquely named disposable database |
| Authenticated concurrent-payment smoke | Passed | Real receptionist/reviewer sessions, denied writes, competing requests and immutable attribution through the web origin |
| API restart verification | Passed | All five invoice balances, six payment records and the complete original audit matched the saved pre-restart evidence |
| Real Chromium-to-SQL scenario | **1 test passed** | Receptionist sign-in, import/match/replay, saved evidence, reviewer sign-in and direct denied requests |
| Routine service-log privacy check | Passed | Matching details and configured passwords did not appear in the checked API/web logs |

The normal API job deliberately skips the SQL upgrade test when `CLINIC_UPGRADE_CONNECTION_STRING` is absent. The separate SQL stack job supplies that connection and executes the same test. Its **one pass and zero skips** establish the database behavior; the API job's skip does not count as execution.

## Workflow results

The original five billing acceptance outcomes remain covered: exact settlement, replay without duplication, distinct payments of the same amount, partial settlement, and explicit matching when the amount alone is ambiguous. Concurrent imports and identical manual matches preserved a single payment allocation and one original matching decision.

The authenticated smoke also sent forged actor and timestamp fields. Stored evidence identified the actual receptionist and a server UTC time. Anonymous requests, reviewer writes, and missing or invalid request tokens were rejected without changing the captured billing or audit state.

The isolated SQL test migrated a database containing a pre-attribution manual match. Its payment, reason and balance survived, and its history remained explicitly legacy. A new match saved an attributed decision; an identical retry by a different receptionist preserved the original actor and timestamp. A deliberately failed audit foreign-key insert rolled back the payment allocation and invoice deduction as well.

The live browser scenario used actual sign-in and SQL Server. Its invoice balance moved from **CAD 40.00 to CAD 38.75 to CAD 38.00** through the two accepted payments and stayed unchanged on replay. After switching to the reviewer, the same actor, invoice, timestamp and reason were visible, and direct reviewer or anonymous writes left the captured state unchanged.

This satisfies the improvement carried from run 0012: live staff-attribution acceptance scenarios increased from **zero to one passing scenario**, while preserving the original billing outcomes.

## Reproduce and operate the local demo

Follow the [README setup and demonstration](../README.md#run-the-development-stack). `python3 tools/setup_dev.py` appends missing local credentials while retaining existing values. On an existing volume, retain its `.env` file: account bootstrap creates missing identities and never resets an existing password, role, name or enabled state. Migrations preserve pre-existing billing data and do not invent historical attribution.

The clean hosted stack is the execution evidence for the container path. Local build, browser and workflow checks supplemented that result; this development workspace did not provide Docker, so no local container run is claimed. The SQL smoke and live browser commands operate on disposable fixtures and should be run only against an expendable development database.

The verified scope is a single-clinic fictional-data workbench. Account administration, password recovery, real payment providers and production identity deployment remain later work. Sessions have a 30-minute absolute lifetime; container replacement can require another sign-in. Audit immutability is enforced by the application and its normal persistence paths, not against a database administrator changing rows directly.

Delivery found no unresolved failing check within this milestone. The next product cycle can define receptionist-created invoices, with concrete acceptance examples and the existing staff, billing and SQL checks retained.
