# Contributing

Use one verifiable clinic workflow per change. Record a concrete example with fictional data, implement it through the normal application entry point, and include the relevant automated or manual results. Keep credentials and real clinic or payment records outside the repository.

Start the application using the [developer quick start](README.md#run-the-development-stack). The API lives under `src/ClinicBilling.Api`, its HTTP contract tests under `tests/ClinicBilling.Api.Tests`, and the TypeScript client under `web`. Local containers are defined by `compose.yaml` and `deploy/`. The frontend uses relative API URLs so that local development and the composed web application exercise the same contract.

All agent work follows [AGENTS.md](AGENTS.md). Run the handoff checker with `--base <ancestor-commit>` to compare the current working tree and committed history with an earlier state. Reviewers should be able to find a before-work commit, the implementation, the verification result and the exact successor prompt. If a check cannot run, name the missing dependency or environmental blocker in the run record.

For a contribution through a pull request, describe the user outcome, the evidence and the matching run. Keep full commit history for agent work when merging so that the before-work record remains independently verifiable. Development checks also run on direct pushes to `main`.
