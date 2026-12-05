---
description: "Use when planning new features, designing technical solutions, or starting any multi-phase implementation. Covers where plans live, phase requirements, and completion steps."
---

# Planning Guidelines

## Where Plans Live

Plans are GitHub issues with the `plan` label, not files in `Docs/`. See issues #2 to #13 for examples.

- Create one with `gh issue create --label plan --title "Plan: <feature>" --body-file <file>`.
- A larger feature gets a GitHub milestone (for example "Backend: Django to .NET"). Each plan in it is its own `plan` issue linked to the milestone.
- Break every plan into numbered phases.

## Issue Structure

```markdown
## Goal

What the plan changes and what stays the same. One line on which checks every phase keeps green.

## Scoreboard

| Metric | Now | Target | Phase |
|---|---|---|---|
| <measured number, with how it was measured> | | | |

## Phase N: <Short Title>

- [ ] Deliverable 1
- [ ] Deliverable 2 (include its tests)

**Done when**: the measurable result and the checks that must pass.
```

## Phase Requirements

Each phase must:

- Leave the repo working and tested. The checks in the Goal pass at the end of every phase.
- List specific deliverables, with tests where possible.
- Have a measurable "Done when" line. Measure the baseline before the plan starts.
- Be completable before the next phase starts.

## Working a Plan

1. Measure the baseline numbers for the Scoreboard.
2. After each phase, run `just lint`, `just build`, the two `just test` batches (see [AGENTS.md](../../AGENTS.md#testing)) and, if the phase touches UI or API flows, `just test-e2e`. Report the commands and results.
3. Tick the phase's checkboxes in the issue body (`gh issue edit <n> --body-file ...`).
4. Post a comment: what changed, what was found (deviations, behaviour changes), the check results and the updated numbers.
5. After the last phase, update `AGENTS.md` and the docs that describe the changed behaviour, post the final Scoreboard, and close the issue.

## Rules

- Plan in phases. Never design a feature as one block.
- Create the issue before starting implementation.
- Never skip the tests of a phase. A failing check blocks the next phase.
- Say plainly in the comment when a check was skipped, hung (exit 124 or 137) or was run by someone else.
