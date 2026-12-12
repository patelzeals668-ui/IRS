# PlantReport 1.0 trial candidate

## Operator steps

1. Back up ProgramData/PlantReport including the SQLite databases and data-protection keys using an approved offline backup while the service is stopped, or use a consistent SQLite backup. Protect the backup as confidential.
2. On a test PC check winver and system type. The x64 installer and WPF project now target Windows build 17763 or later. This is a candidate floor, not a verified OS list. Verify the Windows edition, support lifecycle, service, WebView2, site SQL drivers and installer on a matching disposable image first. SSMS is optional.
3. Use a separate PlantReport username. The site is only a label. A second authorized administrator can reset a password in Users. There is no universal fallback login.
4. Save and test a least-privilege SQL connection in Data Explorer. Have the DBA verify SELECT rights, table size and indexes. Use an indexed reporting view or table with time and an increasing integer identity primary key where possible. Sharing this connection grants access to its archived history. Restrict it to approved users.
5. Open Dashboard, select the connection and database, then the table and source timestamp. Single choices are detected automatically. Press Start collection. The service records up to four selected sources concurrently and continues after desktop close. Add another source without stopping existing sources; pause only the selected source. Existing history is preserved. The Data Explorer preview remains a separate on-demand read.
6. Check the latest source time, collection time, read duration and state. Use Older and Newer for saved data. Reports and exports continue to use their original SQL source. Historical pages contain up to 120 rows.

## Acceptance and limits

- Data lives in ProgramData/PlantReport/history.db alongside the application database. No automatic purge. Size, protect and monitor the disk. Do not delete profiles or data files to resolve a service failure. Restore only from verified backups.
- Each source has its own one-second target timer and retry schedule; slow SQL reads can delay that source. A maximum of four active profiles bounds load. SQLite writes are transactional. It cannot generate a measurement, guarantee hard real-time timing or keep running while Windows is asleep. SQL time and local archive time are separate. Confirm the source time zone with the plant.
- With a single increasing integer IDENTITY primary key, each read takes up to 500 rows in key order, beginning with existing data. Samples and cursor commit together. On restart or outage the next read resumes from that cursor. This assumes append-only data, ordered commits and no reseed. Late commits below the cursor, updates, deleted rows and truncated source tables require reconciliation.
- Otherwise only the newest 100 rows are compared by value and multiplicity. Identical replacements, unstable timestamp ties, large bursts, outages and old rows outside that window can be missed or counted twice. Do not certify continuous capture in this mode.
- Supported selections have up to 256 scalar fields. Binary, complex types and oversized text need a DBA-approved view. Review a table change before restarting collection. Short chart gaps are joined only up to 2.5 seconds. No new rows for 30 seconds is distinguished from a failed or overdue SQL read. Event tables are shown as event records, not continuous process charts.
- In isolation verify controlled inserts, duplicate timestamps, disabled users, service restart without the desktop, network interruption and recovery, backup restore, disk exhaustion, session expiry, trial expiry, Windows repair and uninstall. Compare row counts and identities before customer use. No factory validation has been performed.
