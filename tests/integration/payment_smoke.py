"""Exercise the real billing API through the local web origin, using fresh Compose fixtures."""
import argparse
import json
from concurrent.futures import ThreadPoolExecutor
from threading import Barrier
from urllib.error import HTTPError
from urllib.request import Request, urlopen

ORIGIN = "http://127.0.0.1:5173"
FIXTURES = {
    "INV-080-A": 8000, "INV-080-B": 8000, "INV-100": 10000,
    "INV-075-A": 7500, "INV-075-B": 7500,
}


def equal(actual, expected, label):
    if actual != expected:
        raise AssertionError(f"{label}: expected {expected!r}, got {actual!r}")


def request(path, body=None):
    data = json.dumps(body).encode() if body is not None else None
    req = Request(ORIGIN + path, data=data, headers={"Content-Type": "application/json"})
    try:
        response = urlopen(req, timeout=30)
    except HTTPError as error:
        response = error

    with response:
        raw = response.read()
        try:
            return response.status, json.loads(raw)
        except ValueError as error:
            raise AssertionError(f"{path} returned HTTP {response.status} with invalid JSON: {raw[:200]!r}") from error


def expect(path, status, body=None, error=None):
    received, payload = request(path, body)
    equal(received, status, f"{path} status ({payload!r})")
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


def race(first, second):
    gate = Barrier(2, timeout=15)

    def send(body):
        gate.wait()
        return request(IMPORT, body)

    with ThreadPoolExecutor(max_workers=2) as pool:
        first_result = pool.submit(send, first)
        second_result = pool.submit(send, second)
        return sorted((first_result.result(), second_result.result()), key=lambda pair: pair[0])


def verify_persisted():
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


def exercise():
    equal(balances(), FIXTURES, "smoke test requires the five original, unpaid fixtures")
    equal(expect("/api/payments", 200), [], "smoke test requires an empty payment register")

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
    match = {"invoiceReference": "INV-075-B", "reason": "Fictional receipt confirms invoice B"}
    expect(MATCH, 400, {**match, "reason": "  "}, "invalid_request")
    expect(MATCH, 422, {**match, "invoiceReference": "INV-100"}, "amount_exceeds_balance")
    before_matching = {**FIXTURES, "INV-080-A": 0, "INV-080-B": 0, "INV-100": 4000}
    equal(balances(), before_matching, "unmatched payment and failed writes preserve invoice balances")
    matched = view(payment("PAY-D", 7500, "INV-075-B"), 0)
    equal(expect(MATCH, 200, match), matched, "manual allocation")
    equal(expect(MATCH, 200, match), matched, "exact match replay")
    expect(MATCH, 409, {**match, "reason": "Revised note"}, "already_matched")
    expect(MATCH, 409, {**match, "invoiceReference": "INV-075-A"}, "already_matched")
    equal(expect(IMPORT, 200, unmatched), matched, "original import replay after manual allocation")
    equal(balances(), {**before_matching, "INV-075-B": 0}, "manual allocation affects only selected invoice")

    # Distinct rows contend for one invoice. Exactly one can reserve its last cents.
    accepted, rejected = race(payment("RACE-LEFT", 7500, "INV-075-A"), payment("RACE-RIGHT", 7500, "INV-075-A"))
    equal(accepted[0], 201, "one competing payment accepted")
    equal(rejected, (422, {"code": "amount_exceeds_balance"}), "losing payment rolled back")

    # pay-a and PAY-A must be distinct even on a case-insensitive SQL Server database.
    created, conflict = race(payment("pay-a", 11), payment("pay-a", 12))
    equal(created[0], 201, "one conflicting payload accepted")
    equal(conflict, (409, {"code": "reference_conflict"}), "different payload under the same key")
    verify_persisted()
    rows = indexed("/api/payments", "providerReference")
    equal(rows["pay-a"], created[1], "stored conflict winner matches its HTTP response")
    equal(rows[accepted[1]["providerReference"]], accepted[1], "stored allocation winner matches its HTTP response")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--verify-persisted", action="store_true", help="only read and verify the completed fixture run")
    args = parser.parse_args()
    if args.verify_persisted:
        verify_persisted()
        print("Verified all five invoice balances and six payment records after restart.")
    else:
        exercise()
        print("Verified import, allocation, replay, conflict, rollback and concurrent writes through the web origin.")
