# Instructions for working agents

Start every session from the repository root. Use Python 3.11 or newer and Git 2.36 or newer.

```sh
python3 tools/agentflow.py check
python3 tools/agentflow.py status
python3 tools/agentflow.py next
```

Follow the assignment printed by `next`. Read the last completed run, the current open plan if present, [the role's mission](agents/roles.json), and the relevant source files. Each numbered run belongs to one role. Keep one active owner of the canonical chain. Specialists may assist in parallel on disjoint files under that owner's plan. Record each contributor's intended area before starting and their changes and checks in the owner's outcome. Using the protocol requires no account with a particular model provider.

## Before doing the work

Inspect the starting state. Document the actual baseline, objective, planned changes and observable acceptance checks. Replace the example arguments below with details from the active assignment. Repeat `--plan` and `--accept` for multiple entries.

```sh
python3 tools/agentflow.py begin --role ROLE_ID --objective "What will change" \
  --baseline "Files, current behaviour and observed failures" \
  --plan "Specific action" --accept "Observable result"
```

Commit the new `agents/runs/NNNN/before.json` separately before editing implementation files. A later session with the same open run resumes from its existing plan. Verify branch/HEAD and the working tree before taking over partially completed work. Preserve another contributor's work.

## After doing the work

Exercise the normal entry point and run the affected tests. Write the commands, results, relevant paths and any limitations. If an environment blocks a check, write which check is still pending and give the next agent a way to run it. If a failure prevents a useful handoff, leave the run open and preserve the in-progress change. The successor can resume it from `next`.

```sh
python3 tools/agentflow.py finish --result "Observable outcome" \
  --change "File or behaviour and why it changed" \
  --check "Command or manual check and actual result" \
  --learning "Evidence and a lesson worth carrying forward" \
  --next-role NEXT_ROLE_ID \
  --next-prompt "Read ...; implement or verify ...; run ...; finish when ..."
python3 tools/agentflow.py check
```

Commit the implementation and after record, or commit the implementation first and the after record last. Historical before/after records are immutable. Write a correction in the next run with a reference to the original. When a role has no relevant implementation change, inspect the milestone, record the specific evidence that justifies passing it on, and keep its handoff short.

## The rotation

| Order | Role | Focus |
| --- | --- | --- |
| 01 | Product | Select one user outcome and acceptance examples |
| 02 | Architecture | Settle the data and API contract needed by the milestone |
| 03 | Data | Add schema, constraints, migrations and fixtures |
| 04 | Billing | Implement monetary and allocation rules |
| 05 | Integrations | Handle import, duplicate and replay behaviour |
| 06 | API | Deliver the HTTP contracts and error handling |
| 07 | Frontend | Build the actual receptionist interaction |
| 08 | Accessibility | Test and improve task completion and keyboard access |
| 09 | Security | Check access, privacy and data exposure |
| 10 | Quality | Reproduce the acceptance examples independently |
| 11 | Delivery | Verify clean builds, integration and CI |
| 12 | Retrospective | Compare outcomes with promises and decide the next cycle |

Role 12 adds five required arguments to the usual `finish` command. The CLI saves these together in its after record and shows them to the next product lead and the responsible role. A future retrospective gets the previous measurement for comparison.

| Argument | What to record |
| --- | --- |
| `--review` | What happened to the previous improvement, or a first-cycle baseline |
| `--evidence` | A run number, test result, issue or observed measure that supports the decision |
| `--owner` | One valid role ID responsible for the action |
| `--improve` | The concrete change to make, retain or revise |
| `--measure` | How the next cycle will tell whether it worked, or what condition justifies reopening a closed goal |

At role 12, review the evidence from this cycle and the previous retrospective. Record which earlier improvement was attempted, what changed, and whether to keep, revise or retire it. For a continuing authorized goal, give role 01 **one measurable change** with an owner, an observed baseline and a check to show whether the change helped. For example, if replay broke twice, ask the quality agent to run the replay test on every importer change and compare the next cycle's failures. Change an instruction, test, template or tool when the evidence warrants it. Keep the enforcement checks in place and test changes to them.

When the goal is satisfied or further work requires a decision, role 12 passes `--next-role stop` and writes the closure evidence and conditions for resuming in `--next-prompt`. To start a newly authorized goal after a stop, use `begin --new-goal --role 01-product` with its own objective, baseline, plan and acceptance. No past record needs editing.

## Passing prompts to a local agent process

You can copy the output of `next` into an agent session or let the runner invoke a local coding-agent executable that reads instructions from standard input. Supply an executable you already use and configure it to work in the current checkout and make local commits. For example, for a wrapper named `my-coding-agent` on your PATH:

```sh
python3 tools/run_agents.py --steps 1 -- my-coding-agent
```

With a configured Codex CLI, the stdin form is `python3 tools/run_agents.py --steps 1 -- codex exec -`. The selected local profile needs permission to edit this checkout and make git commits.

Each step launches one process, delivers its exact handoff, waits for it, verifies its recorded work, then hands off to the next role. `--steps 12` permits up to twelve consecutive turns. The runner stops on a closed goal, failure, changed branch, dirty checkout or missing completion. After a failure, inspect `git status`, the latest run and any local commits. Finish or commit recoverable work before resuming. The runner never pushes your commits. A manual role session uses the same record files and can continue the same chain. Publishing configuration or installing a model runner is optional for the manual workflow.
