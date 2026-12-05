#!/usr/bin/env python3
"""Record the 12-role handoff cycle using Python's standard library."""

import argparse
from dataclasses import dataclass
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

from checkpoint_history import check_delivery_order


ROOT = Path(__file__).resolve().parents[1]
RECORD = re.compile(r"agents/runs/[0-9]{4,}/(?:before|after)\.json\Z")
RETROSPECTIVE = "12-retrospective"
REVIEW_FIELDS = {
    "review": "Prior outcome or first-cycle baseline",
    "evidence": "Observed evidence and its source",
    "owner": "Responsible role ID",
    "improve": "Improvement or closure action",
    "measure": "Next cycle measurement or reopening check",
}


class FlowError(ValueError):
    """A role, run, or Git checkpoint violates the handoff contract."""


def read_json(path):
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except (OSError, UnicodeError, json.JSONDecodeError) as exc:
        raise FlowError(f"Cannot read {path}: {exc}") from exc


def field(record, key, location):
    value = record.get(key) if isinstance(record, dict) else None
    if not isinstance(value, str) or not value.strip():
        raise FlowError(f"{location} requires nonempty text for {key}")
    return value


def strings(record, key, location, *, allow_empty=False):
    values = record.get(key)
    if (not isinstance(values, list) or (not allow_empty and not values)
            or any(not isinstance(value, str) or not value.strip() for value in values)):
        raise FlowError(f"{location} requires a list of nonempty strings for {key}")


def roles_at(root):
    path = root / "agents/roles.json"
    records = read_json(path)
    if not isinstance(records, list) or len(records) != 12:
        raise FlowError(f"{path} must contain 12 roles in rotation order")
    roles = {}
    for number, record in enumerate(records, 1):
        role_id = field(record, "id", path)
        if not re.fullmatch(rf"{number:02d}-[a-z]+(?:-[a-z]+)*", role_id):
            raise FlowError(f"{path} has an invalid role ID at position {number}")
        for key in ("name", "mission"):
            field(record, key, path)
        roles[role_id] = record
    if list(roles)[0] != "01-product" or list(roles)[-1] != "12-retrospective":
        raise FlowError("The rotation must start at 01-product and end at 12-retrospective")
    return roles


@dataclass
class Run:
    directory: Path
    before: dict
    after: dict | None


def validate_before(before, expected, path):
    role = field(before, "role", path)
    for key in ("objective", "baseline"):
        field(before, key, path)
    for key in ("plan", "acceptance"):
        strings(before, key, path)
    new_goal = before.get("new_goal", False)
    if type(new_goal) is not bool or new_goal != (expected == "stop"):
        raise FlowError(f"{path}: use --new-goal only to reopen a stopped chain")
    expected = "01-product" if new_goal else expected
    if role != expected:
        raise FlowError(f"{path}: expected role {expected}, got {role}")


def validate_after(after, role, roles, path):
    for key in ("result", "learning", "next_role", "next_prompt"):
        field(after, key, path)
    strings(after, "changes", path, allow_empty=True)
    strings(after, "checks", path)
    rotation = list(roles)
    allowed = [rotation[(rotation.index(role) + 1) % len(rotation)]]
    if role == RETROSPECTIVE:
        allowed.append("stop")
        review = after.get("retrospective")
        if not isinstance(review, dict):
            raise FlowError(f"{path} requires a retrospective with "
                            + ", ".join("--" + key for key in REVIEW_FIELDS))
        for key in REVIEW_FIELDS:
            field(review, key, f"{path} retrospective (--{key})")
        if review["owner"] not in roles:
            raise FlowError(f"{path}: retrospective --owner must be a registered role ID")
    elif "retrospective" in after:
        raise FlowError(f"{path}: retrospective fields are specific to {RETROSPECTIVE}")
    if after["next_role"] not in allowed:
        raise FlowError(f"{path}: {role} must hand off to {' or '.join(allowed)}")


def read_runs(root, roles):
    directory = root / "agents/runs"
    if directory.is_symlink():
        raise FlowError(f"Expected a local directory at {directory}")
    if not directory.exists():
        return []
    folders = []
    for entry in directory.iterdir():
        if entry.is_symlink():
            raise FlowError(f"Unexpected symbolic link {entry}")
        if entry.is_dir() or entry.name.isdecimal():
            if not entry.is_dir() or not re.fullmatch(r"[0-9]{4,}", entry.name):
                raise FlowError(f"Invalid run directory {entry}")
            folders.append(entry)
    runs = []
    expected = "01-product"
    for number, folder in enumerate(sorted(folders, key=lambda path: int(path.name)), 1):
        if folder.name != f"{number:04d}":
            raise FlowError(f"Expected run {number:04d}, found {folder.name}")
        if runs and runs[-1].after is None:
            raise FlowError(f"Open run {runs[-1].directory.name} must finish before {folder.name}")
        for entry in folder.iterdir():
            if (entry.name not in {"before.json", "after.json"} or entry.is_symlink()
                    or not entry.is_file()):
                raise FlowError(f"Unexpected run entry {entry}")
        before_path, after_path = folder / "before.json", folder / "after.json"
        before = read_json(before_path)
        validate_before(before, expected, before_path)
        after = None
        if after_path.exists():
            after = read_json(after_path)
            validate_after(after, before["role"], roles, after_path)
            expected = after["next_role"]
        runs.append(Run(folder, before, after))
    return runs


def git(root, *args, check=True):
    proc = subprocess.run(["git", "-C", str(root), *args], capture_output=True)
    if proc.returncode != 0 and check:
        error = proc.stderr.decode(errors="replace").strip()
        raise FlowError(error or f"Git command failed: git {args[0]}")
    return proc


def paths_in(output):
    return {os.fsdecode(path) for path in output.split(b"\0") if path}


def recorded_at(root, commit):
    output = git(root, "ls-tree", "-rz", "--name-only", commit, "--", "agents/runs").stdout
    return {path for path in paths_in(output) if RECORD.fullmatch(path)}


def changes_since(root, commit):
    output = git(root, "diff", "--no-ext-diff", "--no-renames", "--name-only", "-z",
                 commit, "--").stdout
    return paths_in(output)


def guard_records(root, commit):
    protected = recorded_at(root, commit)
    changes = changes_since(root, commit)
    rewritten = sorted(protected & changes)
    if rewritten:
        raise FlowError("Committed records are immutable: " + ", ".join(rewritten))
    return protected, changes


def published_before(root, after_path, before_path, base, head_records):
    if after_path not in head_records:
        if before_path in head_records:
            return
    else:
        commits = git(root, "log", "--reverse", "--format=%H", "--diff-filter=A",
                      "--no-renames", f"{base}..HEAD", "--", after_path).stdout.splitlines()
        if commits:
            first = commits[0].decode("ascii")
            parents = git(root, "show", "-s", "--format=%P", first).stdout.split()
            for parent in parents:
                if git(root, "cat-file", "-e", f"{parent.decode()}:{before_path}",
                       check=False).returncode == 0:
                    return
    raise FlowError(f"Commit {before_path} in an earlier commit before closing {after_path}")


def check_base(root, ref, runs):
    base = git(root, "rev-parse", "--verify", "--end-of-options", f"{ref}^{{commit}}")
    base = base.stdout.decode("ascii").strip()
    if git(root, "merge-base", "--is-ancestor", base, "HEAD", check=False).returncode:
        raise FlowError(f"{ref} must be an ancestor of HEAD; fetch the comparison history")
    base_records, changes = guard_records(root, base)
    head_records, _ = guard_records(root, "HEAD")
    historical = git(root, "log", "--format=", "--name-only", "--no-renames",
                     "--diff-filter=MDT", f"{base}..HEAD", "--", "agents/runs")
    for path in os.fsdecode(historical.stdout).splitlines():
        if RECORD.fullmatch(path):
            raise FlowError(f"Committed records are immutable: {path} changed in history")
    current_records = set()
    for run in runs:
        prefix = run.directory.relative_to(root).as_posix()
        before_path, after_path = f"{prefix}/before.json", f"{prefix}/after.json"
        current_records.add(before_path)
        if run.after is not None:
            current_records.add(after_path)
            if after_path not in base_records:
                published_before(root, after_path, before_path, base, head_records)
    delivery = any(not path.startswith("agents/runs/") for path in changes)
    if delivery and not (current_records - base_records) and not (runs and runs[-1].after is None):
        raise FlowError("Delivery files changed without an open run or a new handoff record")
    check_delivery_order(root, base)


def show_review(run):
    print(f"Retrospective from agents/runs/{run.directory.name}/after.json")
    for key, label in REVIEW_FIELDS.items():
        print(f"{label}: {run.after['retrospective'][key]}")


def emit_next(runs, roles):
    last = runs[-1] if runs else None
    if last and last.after and last.after["next_role"] == "stop":
        print(f"Stopped after run {last.directory.name}.")
        print(f"Resume condition: {last.after['next_prompt']}")
        show_review(last)
        print("When a new goal is authorized, begin 01-product with --new-goal.")
        return
    opened = bool(last and last.after is None)
    if opened:
        previous = runs[-2] if len(runs) > 1 else None
        role_id = last.before["role"]
        number = len(runs)
    else:
        previous = last
        role_id = previous.after["next_role"] if previous else "01-product"
        number = len(runs) + 1
    role = roles[role_id]
    print(f"{'Resume' if opened else 'Start'} run {number:04d}"
          f" as {role_id} ({role['name']}).")
    print(f"Mission: {role['mission']}")
    for key in ("deliverable", "verify"):
        if role.get(key):
            print(f"{key.capitalize()}: {role[key]}")
    if previous:
        print(f"Predecessor result: {previous.after['result']}")
        print(f"Predecessor learning: {previous.after['learning']}")
        print(f"Predecessor prompt: {previous.after['next_prompt']}")
    else:
        print("Use the authorized project goal for the first product handoff.")
    prior_review = next((run for run in reversed(runs)
                         if run.before["role"] == RETROSPECTIVE and run.after), None)
    if prior_review:
        owner = prior_review.after["retrospective"]["owner"]
        if role_id in {"01-product", RETROSPECTIVE, owner}:
            show_review(prior_review)
        if role_id == RETROSPECTIVE:
            print("Compare the result with the previous measurement. "
                  "Record the outcome in --review and cite its source in --evidence.")
        elif role_id == owner:
            print("Carry out your assigned action and record evidence for the next retrospective.")
    elif role_id == RETROSPECTIVE:
        print("First-cycle baseline: record the starting observation and its evidence.")
    if opened:
        print(f"Objective: {last.before['objective']}")
        print(f"Read the baseline, plan, and acceptance criteria in "
              f"agents/runs/{last.directory.name}/before.json.")
    else:
        print(f"Record prework with begin --role {role_id} --objective TEXT --baseline TEXT "
              "--plan TEXT --accept TEXT.")
    review_flags = ""
    if role_id == RETROSPECTIVE:
        review_flags = " --review TEXT --evidence TEXT --owner ROLE --improve TEXT --measure TEXT"
    print("Commit before.json before implementation. Record the outcome with finish "
          "--result TEXT [--change TEXT] --check TEXT --learning TEXT "
          f"--next-role ROLE --next-prompt TEXT{review_flags}. Commit after.json and the delivery changes.")
    rotation = list(roles)
    successor = rotation[(rotation.index(role_id) + 1) % len(rotation)]
    options = f"{successor} or stop after evaluating the goal" if role_id == rotation[-1] else successor
    print(f"Hand off to {options}.")


def put_json(path, record):
    path.write_text(json.dumps(record, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def begin(root, runs, args):
    if runs and runs[-1].after is None:
        raise FlowError(f"Run {runs[-1].directory.name} is open; resume it with next")
    before = dict(role=args.role, objective=args.objective, baseline=args.baseline,
                  plan=args.plan, acceptance=args.accept)
    if args.new_goal:
        before["new_goal"] = True
    directory = root / "agents/runs" / f"{len(runs) + 1:04d}"
    validate_before(before, runs[-1].after["next_role"] if runs else "01-product",
                    directory / "before.json")
    directory.parent.mkdir(exist_ok=True)
    # Rename a complete directory. Concurrent writers race against a nonempty target.
    with tempfile.TemporaryDirectory(dir=root / "agents", prefix=".agentflow-") as staging:
        source = Path(staging) / "run"
        source.mkdir()
        put_json(source / "before.json", before)
        source.rename(directory)
    print(f"Opened {directory.name} for {args.role}. Commit its before.json before implementation.")


def finish(root, runs, roles, head_records, args):
    if not runs or runs[-1].after is not None:
        raise FlowError("There is no open run to finish")
    run = runs[-1]
    before_path = (run.directory / "before.json").relative_to(root).as_posix()
    if before_path not in head_records:
        raise FlowError(f"Commit {before_path} before implementation and closing this run")
    after = dict(result=args.result, changes=args.change, checks=args.check, learning=args.learning,
                 next_role=args.next_role, next_prompt=args.next_prompt)
    review = {key: getattr(args, key) for key in REVIEW_FIELDS if getattr(args, key) is not None}
    if review:
        after["retrospective"] = review
    destination = run.directory / "after.json"
    validate_after(after, run.before["role"], roles, destination)
    # Hard-link a fully written file. The link operation cannot replace another closure.
    with tempfile.TemporaryDirectory(dir=root / "agents", prefix=".agentflow-") as staging:
        source = Path(staging) / "after.json"
        put_json(source, after)
        os.link(source, destination)
    print(f"Closed {run.directory.name}. Commit its after.json. Next: {args.next_role}.")


def parser():
    cli = argparse.ArgumentParser(description=__doc__)
    commands = cli.add_subparsers(dest="command", required=True)
    check = commands.add_parser("check", help="validate the handoff records")
    check.add_argument("--base", help="enforce checkpoint history since this ancestor Git ref")
    commands.add_parser("status", help="show the active run or successor")
    commands.add_parser("next", help="render a copyable handoff or resume prompt")
    start = commands.add_parser("begin", help="write a new role's before.json")
    for key in ("role", "objective", "baseline"):
        start.add_argument(f"--{key}", required=True)
    for key in ("plan", "accept"):
        start.add_argument(f"--{key}", action="append", required=True)
    start.add_argument("--new-goal", action="store_true", help="reopen a stopped chain")
    close = commands.add_parser("finish", help="write the open role's after.json")
    for key in ("result", "learning", "next-role", "next-prompt"):
        close.add_argument(f"--{key}", required=True)
    close.add_argument("--change", action="append", default=[])
    close.add_argument("--check", action="append", required=True)
    review = close.add_argument_group("required for 12-retrospective")
    for key, label in REVIEW_FIELDS.items():
        review.add_argument(f"--{key}", help=label)
    return cli


def main():
    args = parser().parse_args()
    try:
        roles = roles_at(ROOT)
        runs = read_runs(ROOT, roles)
        if args.command == "next":
            emit_next(runs, roles)
        elif args.command == "status":
            if not runs:
                print("No runs. Next: 01-product.")
            else:
                last = runs[-1]
                state = (f"closed. Next: {last.after['next_role']}" if last.after else
                         "open. Resume with next")
                print(f"Run {last.directory.name} ({last.before['role']}) is {state}.")
        elif args.command == "check":
            if args.base:
                check_base(ROOT, args.base, runs)
            else:
                guard_records(ROOT, "HEAD")
            print(f"Valid handoff chain ({len(runs)} runs).")
        else:
            head_records, _ = guard_records(ROOT, "HEAD")
            if args.command == "begin":
                begin(ROOT, runs, args)
            else:
                finish(ROOT, runs, roles, head_records, args)
    except (ValueError, OSError) as exc:
        print(f"agentflow: {exc}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
