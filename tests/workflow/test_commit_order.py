"""Check prework ordering across real Git commits and branch merges."""

from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools"))
from checkpoint_history import check_delivery_order


BEFORE = "agents/runs/0001/before.json"
AFTER = "agents/runs/0001/after.json"


class CommitOrderTests(unittest.TestCase):
    def setUp(self):
        checkout = tempfile.TemporaryDirectory()
        self.addCleanup(checkout.cleanup)
        self.root = Path(checkout.name)
        self.git("init", "-q", "-b", "main")
        self.git("config", "user.email", "agentflow@example.invalid")
        self.git("config", "user.name", "Handoff tests")
        self.git("config", "commit.gpgsign", "false")
        self.base = self.commit("README.md")

    def git(self, *args):
        return subprocess.run(["git", "-C", self.root, *args], check=True,
                              capture_output=True, text=True).stdout.strip()

    def commit(self, *paths):
        for path in paths:
            target = self.root / path
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_text("{}\n", encoding="utf-8")
        self.git("add", "-A")
        self.git("commit", "-qm", "Add " + ", ".join(paths))
        return self.git("rev-parse", "--short=12", "HEAD")

    def assert_rejected(self, commit):
        with self.assertRaisesRegex(ValueError, commit + ".*without an open run"):
            check_delivery_order(self.root, self.base)

    def test_delivery_before_plan_cannot_be_repaired_by_later_records(self):
        early = self.commit("early.txt")
        self.commit(BEFORE)
        self.commit(AFTER)
        self.assert_rejected(early)

    def test_delivery_and_first_plan_in_same_commit(self):
        self.assert_rejected(self.commit(BEFORE, "early.txt"))

    def test_delivery_after_close_cannot_use_the_next_plan(self):
        self.commit(BEFORE)
        self.commit(AFTER)
        late = self.commit("late.txt")
        self.commit("agents/runs/0002/before.json")
        self.assert_rejected(late)

    def test_open_run_can_deliver_incrementally_and_with_its_close(self):
        self.commit(BEFORE)
        self.commit("increment.txt")
        check_delivery_order(self.root, self.base)
        self.commit("final.txt", AFTER)
        check_delivery_order(self.root, self.base)

    def test_clean_merge_accepts_planned_branch_but_requires_plan_for_extra_changes(self):
        self.git("switch", "-qc", "feature")
        self.commit(BEFORE)
        self.commit("feature.txt", AFTER)
        self.git("switch", "-q", "main")
        self.git("merge", "--no-ff", "-qm", "Integrate feature", "feature")
        check_delivery_order(self.root, self.base)

        (self.root / "extra.txt").write_text("merge-only work\n", encoding="utf-8")
        self.git("add", "extra.txt")
        self.git("commit", "--amend", "--no-edit", "-q")
        self.assert_rejected(self.git("rev-parse", "--short=12", "HEAD"))

    def test_clean_merge_cannot_hide_unplanned_side_branch_delivery(self):
        self.git("switch", "-qc", "feature")
        early = self.commit("early.txt")
        self.commit(BEFORE)
        self.git("switch", "-q", "main")
        self.git("merge", "--no-ff", "-qm", "Integrate feature", "feature")
        self.assert_rejected(early)


if __name__ == "__main__":
    unittest.main()
