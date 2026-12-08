# وضعیت Nexora CodeFlow

The C# RunStore integration test uses a non-superuser PostgreSQL login and a two-connection pool. Eight concurrent submissions produced one run, two claimants obtained one lease, and four repeated completions returned the same event cursor. A foreign organization could not read the events. A separate test process claimed a job and was terminated. Its lease could not be reclaimed before expiry. After expiry (accelerated by updating the fixture deadline), the replacement obtained a higher fence, renewed the lease and completed exactly once. Attempts to renew or complete with the old lease were rejected. This tests the store, not production API authorization or restart of a deployed worker service.

Database checks: scripts/windows/TestDatabase.ps1 runs migrations 001–004 on an isolated PostgreSQL instance. The integration checks cover pinned workflow versions, immutable rows, idempotent run starts, source mismatch, and atomic job completion with replay of a lost response. These are database operations, not a deployed API or durable workflow worker.

Windows desktop preview smoke: invoked the embedded two-file sample through UI Automation, verified two list entries, selected the second and checked its diff path. The CLI verified the same input and rejected a modified base hash. This exercises local review only; it is not an Agent or VM acceptance test.

Build Release, locked restore and the preview CLI smoke passed on Windows with SDK 10.0.103. See README for reproduction. No integrated product criterion has passed yet.

| Criterion | Status | Evidence or missing prerequisite |
|---|---|---|
| AC-01 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-02 | NOT_RUN | PostgreSQL 18 tenant read/write policies and context reset passed on a reused session (scripts/windows/TestDatabase.ps1). API and pool tests are outstanding. |
| AC-03 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-04 | NOT_RUN | Domain checks in tests/PatchChecks cover deterministic control order, branches, joinAll/joinAny, skip and cycle rejection. Durable execution, subworkflows and retry budgets are outstanding. |
| AC-05 | NOT_RUN | Real loopback HTTP and PostgreSQL tested with a signed issues.opened fixture and a Vault KV v2 contract fixture. Accepted delivery, duplicate, unavailable secret service and bad signature tested. Live Vault/TLS, GitHub deliveries, device opt-in and Cron remain unverified or missing. |
| AC-06 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-07 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-08 | NOT_RUN | Domain and CLI verified: atomic proposal rejection, protected/denied paths, original-byte hash, binary rejection, unified diff, candidate manifest and deterministic ordering. Run `dotnet run --project tests/PatchChecks`. Persisted ChangeSet/Artifact and server policy integration are missing; the end-to-end criterion has not run. |
| AC-09 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-10 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-11 | NOT_RUN | PostgreSQL 18 claim, renewal, expiry, stale fence, completion, event replay and conflicting replay checked via scripts/windows/TestDatabase.ps1. Worker process crashes and multi-worker concurrency still require integration tests. |
| AC-12 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-13 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-14 | NOT_RUN | Migration 005 and RunStore.Cancel record actor, reason and cursor and revoke queued or leased work. StoreChecks exercises cross-tenant rejection, concurrent replay and completion races. Guest interruption, publication reconciliation and partial external effects are not integrated. |
| AC-15 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-16 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-17 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-18 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-19 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-20 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-21 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-22 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-23 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-24 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
| AC-25 | NOT_RUN | Migration 007 gates new issue-triggered runs on stored device consent and pins the device/grant on the delivery. StoreChecks exercises absence, mismatch, revocation, expiry and retry. Grants are fixtures; authenticated local grant issuance, device dispatch and the other source/mode gates are outstanding. |
| AC-26 | NOT_RUN | No end-to-end implementation or acceptance command yet; required scenario in acceptance-matrix.md. |
