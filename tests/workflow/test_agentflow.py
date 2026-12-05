"""Exercise the public agentflow CLI in isolated Git repositories."""

from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


REPO = Path(__file__).resolve().parents[2]


class AgentFlowTests(unittest.TestCase):
    def setUp(self):
        workspace = tempfile.TemporaryDirectory()
        self.addCleanup(workspace.cleanup)
        self.root = Path(workspace.name)
        self.script = self.root / "tools/agentflow.py"
        self.script.parent.mkdir()
        shutil.copy(REPO / "tools/agentflow.py", self.script)
        shutil.copy(REPO / "tools/checkpoint_history.py", self.script.parent)
        shutil.copy(REPO / ".gitignore", self.root / ".gitignore")
        (self.root / "agents").mkdir()
        shutil.copy(REPO / "agents/roles.json", self.root / "agents/roles.json")
        self.roles = json.loads((self.root / "agents/roles.json").read_text())
        self.runs = self.root / "agents/runs"
        self.git("init", "-q")
        self.git("config", "user.name", "Handoff tests")
        self.git("config", "user.email", "agentflow@example.invalid")
        self.git("config", "commit.gpgsign", "false")
        (self.root / "delivery.txt").write_text("initial\n")
        self.commit()
        self.base = self.git("rev-parse", "HEAD")

    def git(self, *args):
        return subprocess.run(["git", "-C", self.root, *args], check=True,
                              text=True, capture_output=True).stdout.strip()

    def commit(self):
        self.git("add", "-A")
        self.git("commit", "-qm", "checkpoint")

    def call(self, *args):
        # Each checkout's script locates its own root, even from a nested directory.
        return subprocess.run([sys.executable, self.script, *args], cwd=self.script.parent,
                              text=True, capture_output=True)

    def ok(self, *args):
        result = self.call(*args)
        self.assertEqual(result.returncode, 0, result.stderr)
        return result.stdout

    def rejects(self, message, *args):
        result = self.call(*args)
        self.assertNotEqual(result.returncode, 0, result.stdout)
        self.assertIn(message, result.stderr)

    def start(self, role="01-product"):
        return ("begin", "--role", role, "--objective", "Test the workflow",
                "--baseline", "First pass", "--plan", "Inspect", "--plan", "Review",
                "--accept", "Scenario completes")

    def close(self, role="02-architecture"):
        return ("finish", "--result", "Reviewed", "--change", "Test fixture",
                "--check", "One observed check passed", "--learning", "Keep fixtures small",
                "--next-role", role, "--next-prompt", "Trace the example through the API.")

    def review(self):
        return ("--review", "First cycle took two attempts to prove the import.",
                "--evidence", "Run 0010 documented both attempts.",
                "--owner", "10-quality", "--improve", "Capture import fixtures before the first attempt.",
                "--measure", "Count the attempts to reproduce the import in the next quality run.")

    def after(self, role):
        return dict(result="Reviewed", changes=[], checks=["Observed the result"],
                    learning="Evidence from this role", next_role=role,
                    next_prompt="Verify this example.")

    def before(self, role):
        return dict(role=role, objective="Review", baseline="Documented starting point",
                    plan=["Inspect records"], acceptance=["Example works"])

    def write_record(self, number, phase, record):
        folder = self.runs / f"{number:04d}"
        folder.mkdir(parents=True, exist_ok=True)
        path = folder / f"{phase}.json"
        path.write_text(json.dumps(record, indent=2) + "\n")
        return path

    def test_lifecycle_carries_checkpoint_and_predecessor_forward(self):
        self.assertIn("01-product", self.ok("status"))
        self.assertIn(self.roles[0]["mission"], self.ok("next"))
        self.rejects("expected role 01-product", *self.start("02-architecture"))
        self.ok(*self.start())
        plan = json.loads((self.runs / "0001/before.json").read_text())
        self.assertEqual(plan["plan"], ["Inspect", "Review"])
        self.assertIn("Resume run 0001", self.ok("next"))
        self.rejects("is open", *self.start())
        self.rejects("Commit agents/runs/0001/before.json", *self.close())
        self.commit()
        self.rejects("specific to 12-retrospective", *self.close(), *self.review())
        self.rejects("must hand off to 02-architecture", *self.close("stop"))
        self.rejects("must hand off to 02-architecture", *self.close("03-data"))
        self.ok(*self.close())
        self.ok("check", "--base", self.base)  # after.json exists only on disk
        self.rejects("no open run", *self.close())
        prompt = self.ok("next")
        self.assertIn(self.roles[1]["mission"], prompt)
        self.assertIn("Trace the example through the API.", prompt)
        self.assertIn("Keep fixtures small", prompt)
        self.rejects("expected role 02-architecture", *self.start())
        self.ok(*self.start("02-architecture"))
        self.assertIn("Predecessor prompt: Trace", self.ok("next"))
        self.commit()
        self.ok("check", "--base", self.base)

    def test_checks_open_and_closed_committed_records(self):
        self.ok(*self.start())
        self.commit()
        path = self.runs / "0001/before.json"
        original = path.read_bytes()
        path.write_bytes(original + b"\n")
        self.rejects("immutable", "check", "--base", "HEAD")
        self.rejects("immutable", *self.close())
        path.write_bytes(original)
        self.ok(*self.close())
        self.commit()
        after = self.runs / "0001/after.json"
        after.unlink()
        self.rejects("immutable", "check", "--base", self.base)
        self.git("restore", "--", str(after))
        after.write_text(after.read_text() + "\n")
        self.commit()
        self.rejects("changed in history", "check", "--base", self.base)

    def test_same_commit_cannot_supply_before_and_after(self):
        self.write_record(1, "before", self.before("01-product"))
        self.write_record(1, "after", self.after("02-architecture"))
        self.rejects("in an earlier commit", "check", "--base", self.base)
        self.commit()
        self.rejects("in an earlier commit", "check", "--base", self.base)

    def test_implementation_changes_require_a_record_or_an_open_run(self):
        (self.root / "delivery.txt").write_text("change\n")
        self.rejects("without an open run", "check", "--base", self.base)
        self.ok(*self.start())
        self.ok("check", "--base", self.base)
        self.commit()
        (self.root / "delivery.txt").write_text("in progress\n")
        self.ok("check", "--base", "HEAD")
        self.ok(*self.close())
        self.ok("check", "--base", "HEAD")
        self.commit()
        (self.root / "delivery.txt").write_text("unrecorded after closure\n")
        self.rejects("without an open run", "check", "--base", "HEAD")

    def test_rotation_stop_and_deliberate_new_goal(self):
        for index, role in enumerate(self.roles):
            successor = self.roles[(index + 1) % len(self.roles)]["id"]
            self.ok(*self.start(role["id"]))
            self.commit()
            if index < len(self.roles) - 1:
                self.ok(*self.close(successor))
                self.commit()
        self.ok(*self.close("01-product"), *self.review())
        self.assertIn("Start run 0013 as 01-product", self.ok("next"))
        self.ok("check", "--base", self.base)
        # Roll back the uncommitted test alternative to exercise the stop branch.
        (self.runs / "0012/after.json").unlink()
        self.ok(*self.close("stop"), *self.review())
        self.assertIn("Resume condition: Trace the example", self.ok("next"))
        self.rejects("--new-goal", *self.start())
        self.ok(*self.start(), "--new-goal")
        before = json.loads((self.runs / "0013/before.json").read_text())
        self.assertIs(before["new_goal"], True)
        self.assertIn("Resume run 0013", self.ok("next"))
        self.commit()
        self.ok("check", "--base", self.base)

    def test_retrospective_requires_evidence_and_carries_its_measure_to_the_next_review(self):
        for index, role in enumerate(self.roles):
            self.write_record(index + 1, "before", self.before(role["id"]))
            if index < 11:
                self.write_record(index + 1, "after", self.after(self.roles[index + 1]["id"]))
        self.commit()
        flags = self.review()
        self.assertIn("First-cycle baseline", self.ok("next"))
        self.rejects("requires a retrospective", *self.close("01-product"))
        self.rejects("--measure", *self.close("01-product"), *flags[:-2])
        self.rejects("registered role ID", *self.close("01-product"), *flags, "--owner", "unknown")
        self.assertFalse((self.runs / "0012/after.json").exists())
        self.ok(*self.close("01-product"), *flags)
        after = json.loads((self.runs / "0012/after.json").read_text())
        expected = dict(zip((key[2:] for key in flags[::2]), flags[1::2]))
        self.assertEqual(after["retrospective"], expected)
        prompt = self.ok("next")
        self.assertIn("Start run 0013 as 01-product", prompt)
        for value in expected.values():
            self.assertIn(value, prompt)
        self.assertIn("agents/runs/0012/after.json", prompt)
        for index, role in enumerate(self.roles[:-1]):
            if role["id"] == expected["owner"]:
                prompt = self.ok("next")
                self.assertIn(expected["improve"], prompt)
                self.assertIn(expected["measure"], prompt)
            self.write_record(index + 13, "before", self.before(role["id"]))
            self.write_record(index + 13, "after", self.after(self.roles[index + 1]["id"]))
        prompt = self.ok("next")
        self.assertIn("Start run 0024 as 12-retrospective", prompt)
        self.assertIn("agents/runs/0012/after.json", prompt)
        self.assertIn(expected["measure"], prompt)
        self.ok(*self.start("12-retrospective"))
        self.assertIn(expected["measure"], self.ok("next"))
        self.write_record(24, "after", {**self.after("stop"), "retrospective": {"owner": "10-quality"}})
        self.rejects("--review", "check")

    def test_invalid_schema_gaps_and_later_run_after_open_fail(self):
        self.rejects("--new-goal", *self.start(), "--new-goal")
        self.rejects("nonempty text for objective", *self.start(), "--objective", " ")
        self.rejects("list of nonempty strings for plan", *self.start(), "--plan", "")
        self.write_record(2, "before", self.before("02-architecture"))
        self.rejects("Expected run 0001", "check")
        self.write_record(1, "before", self.before("01-product"))
        self.rejects("must finish before", "check")
        self.write_record(1, "after", {**self.after("02-architecture"), "checks": [1]})
        self.rejects("list of nonempty strings for checks", "check")
        self.write_record(1, "after", self.after("02-architecture"))
        (self.runs / "0002/before.json").unlink()
        self.rejects("Cannot read", "check")

    def test_concurrent_writers_publish_each_record_only_once(self):
        for commands in ((self.start(), self.start()), (self.close(), self.close())):
            with ThreadPoolExecutor(max_workers=2) as pool:
                calls = [pool.submit(self.call, *command) for command in commands]
                results = [call.result() for call in calls]
            self.assertEqual(sorted(result.returncode for result in results), [0, 1])
            self.commit()
        self.ok("check", "--base", self.base)
        self.assertEqual(len(list(self.runs.iterdir())), 1)
        self.assertEqual(len(list((self.runs / "0001").iterdir())), 2)


if __name__ == "__main__":
    unittest.main()
