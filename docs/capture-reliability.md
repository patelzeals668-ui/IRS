# Verify capture on an approved pilot source

PlantReport currently supports two collection modes. With a single increasing SQL
identity primary key it reads after a local checkpoint. The archive rows and
checkpoint commit together; restarting or reconnecting does not reset them.
For complete capture, the source must be append-only, commit new rows in key
order, and retain them until collected. A SQL identity alone does not guarantee
commit order, and unused identity values are not proof of lost records. A retained
or restored source behind the checkpoint is reported as an error; investigate
rather than deleting the archive or resetting the checkpoint.

Without a usable identity it reads the latest 100 rows each poll. A full window
or successive full windows with no overlap may indicate missed records. Window
mode is best-effort and must not be sold as a lossless archive.

## Acceptance, using only a disposable or approved read-only source

1. Record a controlled range of source row keys and compare values and keys with
   preview and exports. Include two rows with identical machine timestamps.
2. In a disposable fixture, stop capture long enough to add more than 500 rows,
   restart it and reconcile the whole range once the collector catches up.
3. Rehearse a source that comes back with a lower maximum key. Confirm the app
   reports the issue and keeps the archived data unchanged.
4. Check Windows service recovery and report discrepancies with time, source and
   both counts. Never run fault-injection steps on operating plant equipment.

Use [the disposable nine-column SQL fixture](fixtures/plantreport-pilot-readings.sql)
to rehearse collection without customer equipment. It creates 503 readings with
one repeated source timestamp; the expected distinct timestamp count is 502.
Point an approved read-only PlantReport test connection at `dbo.PilotReadings`
and select `LogTime`. The seed is a historical backfill, not a live PLC signal.
