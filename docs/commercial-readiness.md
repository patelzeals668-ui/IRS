# PlantReport commercial pilot: release gates

This branch changes production access behavior. Qualify it first on a clean
Windows pilot VM; do not upgrade a plant installation without its approved
reporting scope, a backup, and a rollback plan.

1. **Commission the data source.** Configure an approved SQL Server, database,
   schema and table/view. Grant the service identity only the required SELECT
   permissions. As both admin and operator, verify that unapproved tables are
   absent and direct requests cannot read or export them. See
   [production SQL scope](production-sql-scope.md).
2. **Prove collection.** Use a disposable source first. Reconcile both keys and
   values after restart, a burst beyond one fetch batch, and a source recovery.
   Use [the capture rehearsal](capture-reliability.md). Record Window mode as
   best-effort, not as proof of a complete archive. Never test failures on a
   running production machine.
3. **Prove reporting.** From the Dashboard, select one machine and columns.
   Choose **Machine time**, then match preview, PDF, and Excel with the same
   source period. Verify the separate **Archived time** filter too. See
   [machine and archive clocks](machine-time-reports.md).
4. **Prove the Windows release.** Use a signed, verified build, then record clean
   install, service startup after reboot, and recovery from a protected backup.
   Follow the [Windows and commercial pilot runbook](COMMERCIAL-PILOT.md).
   Confirm that licensing and a read-only connection behave as expected. An
   unsigned build or an untested restore is a no-go for a customer rollout.

Pilot handoff evidence: installer hash and signer, version and configuration
identifier (no credentials), original SQL and archive reconciliation, sample
exports approved for sharing, and Windows recovery results. End the pilot with
a signed-off support and rollback plan; do not imply lossless collection for a
source that cannot support it.
