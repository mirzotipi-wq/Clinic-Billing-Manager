"""Exercise the runner through real subprocesses, on isolated local git repositories."""
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]

WORKER = """\
import json, pathlib, subprocess, sys
message = sys.stdin.read()
assert 'AGENTS.md' in message
roles = json.loads(pathlib.Path('agents/roles.json').read_text())
runs = pathlib.Path('agents/runs')
index = len(list(runs.glob('*/after.json')))
role = roles[index]['id']
def flow(*args):
    subprocess.run([sys.executable, 'tools/agentflow.py', *args], check=True)
def commit(message):
    subprocess.run(['git', 'add', 'agents/runs'], check=True)
    subprocess.run(['git', 'commit', '-qm', message], check=True)
if not (runs / f'{index + 1:04}' / 'before.json').exists():
    flow('begin', '--role', role, '--objective', 'Exercise the CLI contract', '--baseline', 'Temporary git fixture',
         '--plan', 'Invoke a local worker', '--accept', 'Records persist in separate commits')
    commit('Record the plan')
next_role = roles[index+1]['id'] if index+1 < len(roles) else 'stop'
review = []
if next_role == 'stop':
    review = ['--review', 'First-cycle baseline', '--evidence', 'Each process completed its own handoff',
              '--owner', '01-product', '--improve', 'Retain the separately committed baseline',
              '--measure', 'Reopen when a different objective is authorized']
flow('finish', '--result', 'Confirmed the CLI contract', '--change', 'Added the run records',
     '--check', 'Validated the example in an isolated repository',
     '--learning', 'Small recorded runs are reproducible', '--next-role', next_role,
     '--next-prompt', 'Inspect the previous records and verify the acceptance criteria for the next stage.', *review)
commit('Record the result')
"""


class RunnerTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name) / "checkout"
        (self.root / "agents" / "runs").mkdir(parents=True)
        (self.root / "tools").mkdir()
        for file in ("tools/agentflow.py", "tools/run_agents.py", "tools/checkpoint_history.py", "agents/roles.json", ".gitignore"):
            shutil.copyfile(ROOT / file, self.root / file)
        self.worker = Path(temp.name) / "worker.py"
        self.worker.write_text(WORKER, encoding="utf-8")
        for args in (["init", "-q"], ["config", "user.name", "Fixture"], ["config", "user.email", "test@example.invalid"],
                     ["add", "."], ["commit", "-qm", "Initial files"]):
            subprocess.run(["git", *args], cwd=self.root, check=True)

    def invoke(self, *args):
        return subprocess.run([sys.executable, "tools/run_agents.py", *args], cwd=self.root, capture_output=True, text=True)

    def test_passes_two_prompts_to_separate_processes(self):
        command = ["--steps", "2", "--", sys.executable, str(self.worker)]
        result = self.invoke(*command)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertTrue((self.root / "agents/runs/0002/after.json").is_file())
        self.assertFalse((self.root / "agents/runs/0003").exists())

    def test_full_rotation_stops_without_launching_another_process(self):
        result = self.invoke("--steps", "12", "--", sys.executable, str(self.worker))
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(len(list((self.root / "agents/runs").glob("*/after.json"))), 12)
        after_stop = self.invoke("--", sys.executable, "-c", "raise SystemExit(47)")
        self.assertEqual(after_stop.returncode, 0, after_stop.stderr)
        self.assertIn("closed this goal", after_stop.stdout)

    def test_successful_process_without_handoff_is_rejected(self):
        result = self.invoke("--", sys.executable, "-c", "pass")
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("completion", result.stderr)

    def test_failure_preserves_work_and_stops_dispatch(self):
        result = self.invoke("--steps", "2", "--", sys.executable, "-c",
                             "from pathlib import Path; Path('unfinished.txt').touch(); raise SystemExit(8)")
        self.assertIn("code 8", result.stderr)
        retry = self.invoke("--", sys.executable, str(self.worker))
        self.assertIn("uncommitted work", retry.stderr)
        self.assertTrue((self.root / "unfinished.txt").exists())
        self.assertFalse((self.root / "agents/runs/0001").exists())
