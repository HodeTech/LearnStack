# ADR-0114: Web Test and Ownership Matrix Deadlines

## Status

Accepted

**Date:** 2026-12-30
**Accepted:** 2026-12-30
**Deciders:** Codex under @cemil's delegated authority for PR #50
**Bounded supersession:** The matrix settings in ADR-0087, the web aggregate in ADR-0088 and the frontend job in ADR-0092, including their references to those retained settings.

## Decision Drivers

- [PR #50 at cbc23898, attempt 2](https://github.com/HodeTech/LearnStack/actions/runs/52667165040/attempts/2)
  passed. The startup, workers and recovery cases took 166.534, 178.942
  and 168.396 seconds as measured by Vitest. Web took 821.18 seconds.
  The hosted log shows about 218.5 seconds before `pnpm test` and
  378.1 seconds after its success report, about 597 seconds in total.
- [PR #50 at 4954746f, attempt 1](https://github.com/HodeTech/LearnStack/actions/runs/52719134269/job/163160499157)
  reached the final scenario in each group. The last observations recorded
  16 of 17, 4 of 5 and 6 of 7 completed scenarios. All three cases failed
  near the matrix deadline. The web package then exceeded 900 seconds.
  The failure receipts did not establish physical cleanup.
- The same source passed locally in a clean frozen install. The web run took
  464.30 seconds. Local success gives no assurance of hosted fit.

## Considered Options

1. **Adjust the related test deadlines together** (chosen). Keep bounded
   failure, independent clocks, complete case populations and cleanup checks.
2. **Optimize compilation alone.** Reducing repeated work helps successful
   runs. The variation between runners leaves little room for a slower run.
3. **Change only one timer or retry the failure.** The other clocks can
   still interrupt the run. A successful retry would leave the same limits.
4. **Parallelize or omit real launches.** This would change the CPU and
   process model or reduce the scenarios exercised.

## Decision

LearnStack applies these settings only to test orchestration.

| Owner | Previous | Current |
|---|---:|---:|
| Outer and private ownership matrix, each starting independently | 180 s | 240 s |
| Synchronous matrix subprocess signal request | 210 s | 270 s |
| Startup, workers and recovery Vitest cases, each | 220 s | 280 s |
| Discovered canonical `apps/web` package | 900 s | 1,140 s |
| Frontend GitHub Actions job | 30 min | 40 min |

The three additional minutes across the sequential matrix groups and
one minute for other web work add four minutes to the package allowance.
Counting all three tested workspaces gives 1,140 + 360 + 180 = 1,680
nominal seconds. A 2,400-second job leaves 720 nominal seconds for setup,
build, ingress and other overhead. The previous nominal allowance of
540 seconds for two workspaces fell short of the observed 597 seconds
outside the test step. The successful run used less than each package's
ceiling, including just 1.16 seconds of Vitest time for UI. These settings are engineering allowances. Each clock starts
separately and the arithmetic guarantees neither completion nor cleanup.

## Context

The Vitest case times include the synchronous driver invocation. The two
matrix timers start inside their respective drivers. The last operation
in a failure receipt cannot establish the cause of delay. A synchronous
subprocess timeout requests a signal and may still wait for return.
Vitest cannot preempt a blocked synchronous call.

## Consequences

A stalled matrix can take another minute to fail. The frontend job may
occupy a runner for ten extra minutes. There is no automatic retry or
further increase. Two web file workers, one sequential ownership spec,
all real launches, the SDK and other package limits, the separate initial
and router drivers, product timers and the per-runtime 120-second event
limit stay in force. Deadline expiry remains failure, even after cleanup.
Verify the full workflow on the candidate source under
[Testing 06](../standards/06-testing.md#frontend-guarded-execution).
Backend qualification requirements remain unchanged.

## References

- [Native frontend proof windows](0087-native-frontend-proof-windows.md)
- [Frontend CI completion windows](0088-frontend-ci-completion-windows.md)
- [SDK completion and frontend job windows](0092-sdk-completion-and-frontend-job-windows.md)
- [Testing 06](../standards/06-testing.md#frontend-guarded-execution)
- [Frontend guard](../../scripts/run-frontend-tests.mjs)
- [Workflow](../../.github/workflows/ci.yml)
