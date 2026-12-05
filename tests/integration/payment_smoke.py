"""Exercise real staff sign-in and billing through the local web origin on fresh Compose fixtures.

Set CLINIC_RECEPTIONIST_PASSWORD and CLINIC_REVIEWER_PASSWORD to the fictional
accounts' configured bootstrap passwords. No authentication bypass is used.
"""
import argparse
import copy
import json
import os
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timedelta, timezone
from http.cookiejar import CookieJar
from pathlib import Path
from threading import Barrier
from urllib.error import HTTPError
from urllib.request import HTTPCookieProcessor, Request, build_opener

ORIGIN = "http://127.0.0.1:5173"
FIXTURES = {
    "INV-080-A": 8000, "INV-080-B": 8000, "INV-100": 10000,
    "INV-075-A": 7500, "INV-075-B": 7500,
}


def equal(actual, expected, label):
    if actual != expected:
        raise AssertionError(f"{label}: expected {expected!r}, got {actual!r}")


class Session:
    def __init__(self):
        self.cookies = CookieJar()
        self.opener = build_opener(HTTPCookieProcessor(self.cookies))
        self.token = None

    def clone(self):
        """Use an independent cookie jar per competing request, without another login."""
        other = Session()
        for cookie in self.cookies:
            other.cookies.set_cookie(copy.copy(cookie))
        other.token = self.token
        return other

    def request(self, path, body=None, *, csrf=True):
        data = json.dumps(body).encode() if body is not None else None
        headers = {"Content-Type": "application/json"}
        if body is not None and csrf and self.token is not None:
            headers["X-CSRF-TOKEN"] = self.token
        req = Request(ORIGIN + path, data=data, headers=headers)
        try:
            response = self.opener.open(req, timeout=30)
        except HTTPError as error:
            response = error

        with response:
            equal(response.geturl(), ORIGIN + path, f"{path} must not redirect")
            if "no-store" not in response.headers.get("Cache-Control", ""):
                raise AssertionError(f"{path} must prevent caching of staff/billing responses")
            raw = response.read()
            if response.status == 204:
                equal(raw, b"", f"{path} has no response body")
                return response.status, None
            try:
                return response.status, json.loads(raw)
            except ValueError as error:
                # Do not include response bytes: an incorrect auth response could contain a secret.
                raise AssertionError(f"{path} returned HTTP {response.status} with invalid JSON") from error

    def refresh_token(self):
        payload = expect("/api/auth/csrf", 200, client=self)
        if set(payload) != {"token"} or not isinstance(payload["token"], str) or not payload["token"]:
            raise AssertionError("CSRF endpoint must return a nonempty request token")
        self.token = payload["token"]

    def login(self, role):
        password = os.environ.get(f"CLINIC_{role.upper()}_PASSWORD")
        if not password:
            raise AssertionError(f"Set CLINIC_{role.upper()}_PASSWORD to the configured fictional staff password")
        self.refresh_token()
        expected_staff = {
            "id": f"staff-{role}", "username": f"{role}.demo", "role": role,
            "displayName": "Alex Receptionist" if role == "receptionist" else "Riley Reviewer",
        }
        payload = expect("/api/auth/login", 200,
                         {"username": expected_staff["username"], "password": password}, client=self)
        if (not isinstance(payload, dict) or set(payload) != {"staff"}
                or not isinstance(payload["staff"], dict) or set(payload["staff"]) != set(expected_staff)):
            raise AssertionError("Login must return only the public staff identity fields")
        equal(payload["staff"], expected_staff, "login establishes the expected staff identity")
        # Antiforgery tokens are tied to the principal; an anonymous token cannot be reused.
        self.refresh_token()
        equal(expect("/api/auth/session", 200, client=self), payload, "authenticated session identity")
        return self


staff_session = None


def request(path, body=None, *, client=None, csrf=True):
    client = client or staff_session
    if client is None:
        raise AssertionError("Create a real staff session before requesting billing data")
    return client.request(path, body, csrf=csrf)


def expect(path, status, body=None, error=None, *, client=None, csrf=True):
    received, payload = request(path, body, client=client, csrf=csrf)
    equal(received, status, f"{path} status")
    if error is not None:
        equal(payload, {"code": error}, f"{path} error")
    return payload


def indexed(path, key):
    rows = expect(path, 200)
    result = {row[key]: row for row in rows}
    equal(len(result), len(rows), f"unique {key} in {path}")
    return result


def balances():
    invoices = indexed("/api/invoices", "invoiceReference")
    equal({key: row["totalCents"] for key, row in invoices.items()}, FIXTURES, "fixture totals")
    return {key: row["outstandingCents"] for key, row in invoices.items()}


def payment(ref, cents, invoice=None):
    return {"providerReference": ref, "amountCents": cents, "invoiceReference": invoice}


def view(body, balance):
    return {**body, "status": "unmatched" if balance is None else "applied", "outstandingCents": balance}


IMPORT = "/api/payments/import"
MATCH = "/api/payments/PAY-D/match"
AUDIT = "/api/payments/PAY-D/audit"
REASON = "Fictional receipt confirms invoice B"
NO_MATCH = {"status": "not_manually_matched", "audit": None}


def race(first, second, path=IMPORT):
    gate = Barrier(2, timeout=15)

    def send(body, client):
        gate.wait()
        return request(path, body, client=client)

    with ThreadPoolExecutor(max_workers=2) as pool:
        first_result = pool.submit(send, first, staff_session.clone())
        second_result = pool.submit(send, second, staff_session.clone())
        return sorted((first_result.result(), second_result.result()), key=lambda pair: pair[0])


def snapshot():
    rows = indexed("/api/payments", "providerReference")
    return {
        "balances": balances(), "payments": rows,
        "audits": {ref: expect(f"/api/payments/{ref}/audit", 200) for ref in rows},
    }


def verify_denied_writes(reviewer):
    before = snapshot()
    anonymous = Session()
    for path in ("/api/invoices", "/api/payments", AUDIT):
        expect(path, 401, error="authentication_required", client=anonymous)
    match = {"invoiceReference": "INV-075-B", "reason": REASON}
    for path, body in ((IMPORT, payment("DENIED-PAYMENT", 1)), (MATCH, match)):
        expect(path, 401, body, "authentication_required", client=anonymous)
        # Role denial takes precedence over a missing request token.
        expect(path, 403, body, "access_denied", client=reviewer, csrf=False)
        expect(path, 403, body, "access_denied", client=reviewer)
        expect(path, 400, body, "invalid_csrf_token", csrf=False)
        invalid_token = staff_session.clone()
        invalid_token.token = "not-a-valid-token"
        expect(path, 400, body, "invalid_csrf_token", client=invalid_token)
    equal(snapshot(), before, "anonymous, reviewer and invalid-CSRF writes leave billing/audit unchanged")
    equal(expect("/api/invoices", 200, client=reviewer), expect("/api/invoices", 200), "reviewer reads balances")
    equal(expect("/api/payments", 200, client=reviewer), expect("/api/payments", 200), "reviewer reads payments")


def verify_audit(payload, *, earliest=None, latest=None):
    equal(set(payload), {"status", "audit"}, "match history envelope")
    equal(payload["status"], "attributed", "saved manual match is attributed")
    audit = payload["audit"]
    if not isinstance(audit, dict):
        raise AssertionError("An attributed match must include a saved decision")
    equal(set(audit), {"providerReference", "invoiceReference", "actorId", "actorDisplayName", "matchedAtUtc", "reason"},
          "public audit fields")
    equal({key: value for key, value in audit.items() if key != "matchedAtUtc"}, {
        "providerReference": "PAY-D", "invoiceReference": "INV-075-B",
        "actorId": "staff-receptionist", "actorDisplayName": "Alex Receptionist", "reason": REASON,
    }, "server-established actor, invoice and exact trimmed reason")
    timestamp = datetime.fromisoformat(audit["matchedAtUtc"].replace("Z", "+00:00"))
    equal(timestamp.utcoffset(), timedelta(0), "audit timestamp is UTC")
    if earliest is not None and not earliest <= timestamp <= latest:
        raise AssertionError("Server match timestamp must fall within the observed match request interval")
    return payload


def verify_persisted(expected_audit=None):
    equal(balances(), {**dict.fromkeys(FIXTURES, 0), "INV-100": 4000}, "final balances")
    rows = indexed("/api/payments", "providerReference")
    winners = rows.keys() & {"RACE-LEFT", "RACE-RIGHT"}
    equal(len(winners), 1, "exactly one competing provider settled the invoice")
    expected = {
        "PAY-A": view(payment("PAY-A", 8000, "INV-080-A"), 0),
        "PAY-B": view(payment("PAY-B", 8000, "INV-080-B"), 0),
        "PAY-C": view(payment("PAY-C", 6000, "INV-100"), 4000),
        "PAY-D": view(payment("PAY-D", 7500, "INV-075-B"), 0),
    }
    winner = next(iter(winners))
    expected[winner] = view(payment(winner, 7500, "INV-075-A"), 0)
    case_distinct = rows.get("pay-a", {})
    if case_distinct.get("amountCents") not in (11, 12):
        raise AssertionError(f"missing or incorrect case-distinct payment: {case_distinct}")
    expected["pay-a"] = view(payment("pay-a", case_distinct["amountCents"]), None)
    equal(rows, expected, "durable payment register")
    actual_audit = verify_audit(expect(AUDIT, 200))
    if expected_audit is not None:
        equal(actual_audit, expected_audit, "restart retains original actor, timestamp, invoice and reason exactly")
    for ref in rows.keys() - {"PAY-D"}:
        equal(expect(f"/api/payments/{ref}/audit", 200), NO_MATCH, f"{ref} has no fabricated manual attribution")
    return actual_audit


def exercise():
    reviewer = Session().login("reviewer")
    equal(balances(), FIXTURES, "smoke test requires the five original, unpaid fixtures")
    equal(expect("/api/payments", 200), [], "smoke test requires an empty payment register")
    verify_denied_writes(reviewer)

    exact = payment("PAY-A", 8000, "INV-080-A")
    replay, creation = race(exact, exact)
    equal([replay, creation], [(200, view(exact, 0)), (201, view(exact, 0))], "concurrent replay")
    equal(expect(IMPORT, 200, exact), view(exact, 0), "sequential replay")
    expect(IMPORT, 409, {**exact, "amountCents": 7999}, "reference_conflict")
    expect(IMPORT, 409, {**exact, "invoiceReference": "INV-080-B"}, "reference_conflict")
    equal(balances(), {**FIXTURES, "INV-080-A": 0}, "failed conflicting imports leave balances intact")

    second = payment("PAY-B", 8000, "INV-080-B")
    equal(expect(IMPORT, 201, second), view(second, 0), "same amount, distinct provider reference")
    partial = payment("PAY-C", 6000, "INV-100")
    equal(expect(IMPORT, 201, partial), view(partial, 4000), "partial settlement")

    expect(IMPORT, 422, payment("UNKNOWN", 100, "INV-MISSING"), "invoice_not_found")
    expect(IMPORT, 422, payment("EXCESS", 4001, "INV-100"), "amount_exceeds_balance")
    unmatched = payment("PAY-D", 7500)
    equal(expect(IMPORT, 201, unmatched), view(unmatched, None), "unallocated payment")
    match = {"invoiceReference": "INV-075-B", "reason": REASON}
    expect(MATCH, 400, {**match, "reason": "  "}, "invalid_request")
    expect(MATCH, 422, {**match, "invoiceReference": "INV-100"}, "amount_exceeds_balance")
    before_matching = {**FIXTURES, "INV-080-A": 0, "INV-080-B": 0, "INV-100": 4000}
    equal(balances(), before_matching, "unmatched payment and failed writes preserve invoice balances")
    equal(expect(AUDIT, 200), NO_MATCH, "rejected allocations leave no audit")
    verify_denied_writes(reviewer)
    matched = view(payment("PAY-D", 7500, "INV-075-B"), 0)
    # Unknown actor/time fields are untrusted input; neither concurrent request may attribute them.
    spoofed_match = {**match, "reason": f"  {REASON}  ", "actorId": "staff-reviewer",
                     "actorDisplayName": "Spoofed requester", "matchedAtUtc": "2000-01-01T00:00:00Z"}
    earliest = datetime.now(timezone.utc)
    equal(race(spoofed_match, spoofed_match, path=MATCH), [(200, matched), (200, matched)],
          "concurrent identical manual matches settle once")
    latest = datetime.now(timezone.utc)
    original_audit = verify_audit(expect(AUDIT, 200), earliest=earliest, latest=latest)
    equal(expect(MATCH, 200, match), matched, "exact match replay")
    expect(MATCH, 409, {**match, "reason": "Revised note"}, "already_matched")
    expect(MATCH, 409, {**match, "invoiceReference": "INV-075-A"}, "already_matched")
    equal(expect(IMPORT, 200, unmatched), matched, "original import replay after manual allocation")
    equal(balances(), {**before_matching, "INV-075-B": 0}, "manual allocation affects only selected invoice")
    equal(expect(AUDIT, 200), original_audit, "replays and conflicts preserve the entire first decision")
    equal(expect(AUDIT, 200, client=reviewer), original_audit, "reviewer sees original staff matching evidence")
    verify_denied_writes(reviewer)

    # Distinct rows contend for one invoice. Exactly one can reserve its last cents.
    accepted, rejected = race(payment("RACE-LEFT", 7500, "INV-075-A"), payment("RACE-RIGHT", 7500, "INV-075-A"))
    equal(accepted[0], 201, "one competing payment accepted")
    equal(rejected, (422, {"code": "amount_exceeds_balance"}), "losing payment rolled back")

    # pay-a and PAY-A must be distinct even on a case-insensitive SQL Server database.
    created, conflict = race(payment("pay-a", 11), payment("pay-a", 12))
    equal(created[0], 201, "one conflicting payload accepted")
    equal(conflict, (409, {"code": "reference_conflict"}), "different payload under the same key")
    verify_persisted(original_audit)
    rows = indexed("/api/payments", "providerReference")
    equal(rows["pay-a"], created[1], "stored conflict winner matches its HTTP response")
    equal(rows[accepted[1]["providerReference"]], accepted[1], "stored allocation winner matches its HTTP response")
    expect("/api/auth/logout", 204, {}, client=reviewer)
    reviewer.refresh_token()
    expect("/api/auth/session", 401, error="authentication_required", client=reviewer)
    expect("/api/payments", 401, error="authentication_required", client=reviewer)
    return original_audit


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--verify-persisted", action="store_true", help="only read and verify the completed fixture run")
    parser.add_argument("--audit-evidence", type=Path,
                        help="temporary JSON path outside the repository: write the original audit, or compare it after restart")
    args = parser.parse_args()
    if args.audit_evidence:
        args.audit_evidence = args.audit_evidence.resolve()
        repository = Path(__file__).resolve().parents[2]
        if args.audit_evidence.is_relative_to(repository):
            parser.error("--audit-evidence must be outside the repository")
        if args.verify_persisted and not args.audit_evidence.is_file():
            parser.error("the original --audit-evidence file is required for a restart comparison")
    required = ["CLINIC_RECEPTIONIST_PASSWORD"]
    if not args.verify_persisted:
        required.append("CLINIC_REVIEWER_PASSWORD")
    for variable in required:
        if not os.environ.get(variable):
            parser.error(f"set {variable} to the fictional account's configured password")
    staff_session = Session().login("receptionist")
    if args.verify_persisted:
        original = json.loads(args.audit_evidence.read_text()) if args.audit_evidence else None
        verify_persisted(original)
        print("Verified all five invoice balances, six payment records and staff matching evidence after restart.")
    else:
        audit = exercise()
        if args.audit_evidence:
            args.audit_evidence.parent.mkdir(parents=True, exist_ok=True)
            with args.audit_evidence.open("w", encoding="utf-8") as output:
                os.chmod(args.audit_evidence, 0o600)
                json.dump(audit, output, indent=2)
                output.write("\n")
        print("Verified real staff sessions, denied writes, immutable attribution, import/replay and concurrent billing through the web origin.")
