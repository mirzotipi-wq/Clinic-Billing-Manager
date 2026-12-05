"""Check delivery commits against the handoff state that preceded each one."""

from functools import cache
import re
import subprocess


def check_delivery_order(root, base):
    """Require a committed, open plan for each delivery introduced since base."""
    def git(*args):
        result = subprocess.run(["git", "-C", root, *args], capture_output=True)
        if result.returncode:
            raise ValueError(result.stderr.decode(errors="replace").strip() or
                             f"git {args[0]} failed while checking handoff history")
        return result.stdout

    @cache
    def open_in_tree(tree):
        if not tree:
            return False
        paths = set(git("ls-tree", "-rz", "--name-only", tree).split(b"\0"))
        return any(re.fullmatch(rb"[0-9]{4,}/before\.json", path) and
                   path.replace(b"/before.json", b"/after.json") not in paths
                   for path in paths)

    # Include the merged branches: checking only the main line would allow a
    # clean merge to hide a delivery made before the branch's own plan.
    commits = git("rev-list", "--topo-order", "--reverse", "--parents", f"{base}..HEAD")
    delivery_paths = ":(top,exclude)agents/runs/**"
    for line in commits.decode("ascii").splitlines():
        commit, *parents = line.split()
        revisions = [parents[0], commit] if parents else [commit]
        changes = git("diff-tree", "--root", "--no-commit-id", "-r", "--name-only",
                      "--no-renames", "-z", *revisions, "--", delivery_paths)
        if not changes:
            continue

        if parents:
            # One listing per distinct record snapshot, even through long runs.
            tree = git("ls-tree", "--format=%(objectname)", parents[0], "--", "agents/runs")
            if open_in_tree(tree.strip().decode("ascii")):
                continue

        if len(parents) == 2:
            # Replay the automatic merge. Only a delivery adjustment made by
            # the merge itself needs a new/open plan on its first parent.
            changes = git("show", "--remerge-diff", "--format=", "--name-only",
                          "--no-renames", "-z", commit, "--", delivery_paths)
            if not changes:
                continue

        raise ValueError(f"Delivery commit {commit[:12]} was made without an open run "
                         "on its first parent. Commit before.json before implementation "
                         "and finish delivery before closing the run.")
