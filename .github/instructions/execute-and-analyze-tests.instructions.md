---
description: "Use when executing test suites, running tests and analyzing results, checking test pass/fail status, measuring coverage progress, or iterating on test generation after a test run."
---

# Test Execution and Analysis Instructions

## Execution Steps

1. **Run full test suite**: `just coverage` (frontend) or `just net-coverage` (backend), one at a time
2. **Generate coverage report**: extract uncovered lines
3. **Analyze failures**: identify patterns in failing tests
4. **Measure progress**: compare against previous coverage metrics

## Analysis Framework

- **Coverage Gaps**: which functions/branches need tests?
- **Test Quality**: are tests comprehensive or just hitting lines? Line coverage is not proof. After writing a test, break the line it guards (for example `>` to `>=`) in a scratch copy and confirm the test fails. At 98.5% backend coverage, two such bugs in `Fields.cs` still passed the full suite.
- **Failure Patterns**: common causes of test failures
- **Next Actions**: specific tests to generate next

## Breaking a rule in a scratch copy

Never break product code in the working tree: other agents build it too.

1. Copy the last commit outside the repo: `git archive HEAD | tar x -C <scratch>`. Copy your changed specs over it.
2. Link `node_modules` and `Frontend/node_modules` into the copy. Run `node_modules/.bin/ng test --watch=false --include=<spec>` there, or `dotnet test --filter <class>` in its `Backend/`, under the test lock.
3. Read the output. The run must show failed tests. No test count means that the broken code did not compile (unused variables are errors), which proves nothing.
4. If an existing test fails too, your new test may be a duplicate. Remove it if it adds nothing.

## Success Metrics

- Overall coverage percentage
- Number of uncovered lines reduced
- Test execution speed
- Test reliability (pass/fail ratio)

## Commands

```bash
just coverage                     # Angular unit tests in three batches (two Forms, one auth), merged TypeScript line coverage table
just fe test '--include=forms/src/app/pages/**/*.spec.ts'   # some frontend specs
# if a full `just test` run is OOM-killed (exit 137), run it in the same two batches:
just test '--include=forms/src/app/pages/**/*.spec.ts'
just test '--include=forms/src/app/{lib,api,ui,survey,builder,layouts}/**/*.spec.ts' '--include=forms/src/app/*.spec.ts' '--include=../../shared/**/*.spec.ts'
just test-auth                    # the auth app
just net-coverage                 # .NET tests plus a per-file coverage table
just test-e2e                     # Playwright, needs both APIs (:8100 and :8000); starts both dev servers if none run
```

## Output Requirements

After running, report:

```
COVERAGE STATUS:
- Current: XX%
- Target: 80%+
- Gap: XX uncovered lines

NEXT ACTIONS:
1. Generate tests for: [specific file/function]
2. Fix failing tests in: [specific area]
3. Improve coverage in: [priority modules]
```

Continue iterating until coverage targets are met.
