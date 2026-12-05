"""Pass one recorded handoff at a time to an operator-supplied local coding agent."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
FLOW = [sys.executable, str(ROOT / "tools" / "agentflow.py")]


class RunnerError(Exception):
    pass


def read_command(args):
    attempt = subprocess.run(args, cwd=ROOT, capture_output=True, text=True)
    if attempt.returncode:
        raise RunnerError(attempt.stderr.strip() or attempt.stdout.strip() or f"Failed: {args[0]}")
    return attempt.stdout.strip()


def head():
    return read_command(["git", "rev-parse", "HEAD"])


def require_clean():
    if read_command(["git", "status", "--porcelain=v1", "--untracked-files=all"]):
        raise RunnerError("The checkout contains uncommitted work. Review and commit the current agent's work before running another agent.")


def next_run():
    directory = ROOT / "agents" / "runs"
    runs = sorted((path for path in directory.glob("*") if path.is_dir() and path.name.isdecimal()),
                  key=lambda path: int(path.name))
    if not runs:
        return ROOT / "agents" / "runs" / "0001"
    last = runs[-1]
    after = last / "after.json"
    if not after.exists():
        return last
    if json.loads(after.read_text(encoding="utf-8"))["next_role"] == "stop":
        return None
    return last.with_name(f"{int(last.name) + 1:04d}")


def dispatch(command, steps):
    require_clean()
    branch = read_command(["git", "symbolic-ref", "--short", "HEAD"])
    for _ in range(steps):
        read_command(FLOW + ["check"])
        run = next_run()
        if run is None:
            print("The retrospective closed this goal. Its final handoff records the conditions for starting another.")
            break
        base = head()
        prompt = read_command(FLOW + ["next"])
        instructions = (
            f"\n\nWork in this checkout on run {run.name} only. Read AGENTS.md. "
            "Commit the before record separately before implementation, or resume the existing record. "
            "Use agentflow finish to record actual evidence and the next agent's prompt. "
            "Commit your work and the completed record to the current local branch. "
            "Leave a clean checkout. Publishing is handled separately.\n"
        )
        print(f"Passing run {run.name} to {command[0]}", flush=True)
        agent = subprocess.run(command, cwd=ROOT, input=prompt + instructions, text=True)
        if agent.returncode:
            raise RunnerError(f"Agent exited with code {agent.returncode} on run {run.name}. Review its work and resume the recorded run.")
        if read_command(["git", "symbolic-ref", "--short", "HEAD"]) != branch:
            raise RunnerError("The agent changed branches. Review the checkout before continuing.")
        require_clean()
        if not (run / "after.json").is_file() or head() == base:
            raise RunnerError(f"Run {run.name} has no newly committed completion. Review it before continuing.")
        if run.with_name(f"{int(run.name) + 1:04d}").exists():
            raise RunnerError("The agent started a second run in one invocation. Review its commits before continuing.")
        read_command(FLOW + ["check", "--base", base])
        print(f"Verified run {run.name} at {head()[:12]}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--steps", type=int, choices=range(1, 13), default=1, metavar="1..12")
    parser.add_argument("command", nargs=argparse.REMAINDER, help="-- followed by an agent command that reads its prompt from stdin")
    args = parser.parse_args()
    command = args.command[1:] if args.command[:1] == ["--"] else args.command
    if not command:
        parser.error("provide a local agent executable after --")
    try:
        lock = Path(read_command(["git", "rev-parse", "--absolute-git-dir"])) / "clinic-agent-runner.lock"
        try:
            handle = lock.open("x", encoding="utf-8")
        except FileExistsError:
            raise RunnerError(f"Another runner owns {lock}. If it stopped unexpectedly, verify its PID is gone before removing the lock.") from None
        try:
            with handle:
                handle.write(f"{os.getpid()}\n")
            dispatch(command, args.steps)
        finally:
            lock.unlink(missing_ok=True)
    except (OSError, RunnerError, KeyboardInterrupt) as error:
        print(f"Runner stopped: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
