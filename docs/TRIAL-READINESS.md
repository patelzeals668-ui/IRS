# PlantReport trial readiness

Engineering preview. Do not deploy this branch to a factory yet.

## Site checklist

1. Record Windows edition, build (winver), OS architecture and the exact setup error. The original setup floor was build 19045. The x64 trial candidate targets build 17763 for testing. See CONTINUOUS-HISTORY.md for background collection. Neither value demonstrates tested compatibility. Verify on disposable Windows machines before approving a site.
2. Protect the repository and rotate any test credentials used elsewhere. Local databases and data protection files were tracked in the original upload. Removing current copies cannot revoke previously disclosed files. Preserve local data outside the checkout before merging. Do not reuse these development keys at customer sites.
3. Run setup with an approved administrator on an isolated test machine. Confirm WebView2, service startup, health, desktop opening and initial administrator setup while offline. Check 45 days on the License page. An upgrade should retain the earliest recorded start. Verify backups and rollback before upgrading any existing installation.
4. In Data Explorer test the saved connection and inspect the SQL login. A Windows service can connect under a different principal from SSMS. Confirm the actual identity on the target instance. A visible database can have HAS_DBACCESS = 0 for several reasons. The application cannot infer a missing login from this value.
5. Ask the DBA to verify the server login, database state and user SID. For a restricted online database use the administrator preview for a single approved table or view. The DBA must verify the instance, identity, object and effective privileges in a separate authorized session. Record approval and execution in the site's change log. No script is executed by PlantReport. Retest and run a bounded preview. Do not grant server administration or grant broad write privileges.
6. Compare historical preview, reports, PDF and Excel against the same frozen test dataset. Verify audit history and settings after service restart and upgrade.

## Live snapshots

Select a saved connection and table with a datetime, datetime2, datetimeoffset or smalldatetime column. Select 1–24 numeric columns. Choose the timestamp and interval and start monitoring. Polling defaults to one second. Set an interval appropriate to the source and review the query plan with the DBA first. A TOP limit alone cannot prevent a scan without a suitable index.

The authenticated POST endpoint uses long polling. The server gates requests for each identical connection, selection and interval. Each response carries a version for the next request. The server limits feeds to 32 and simultaneous requests per feed to 64. A paused or closed view stops asking for samples. No background SQL runs without requests. Temporary failures retain the last displayed values and use capped backoff.

Each snapshot replaces the previous window. SQL orders up to 100 rows by timestamp and all primary key columns descending. Null timestamps are excluded. No timestamp-only cursor or client-side deduplication is used. Keyless timestamp ties have no guaranteed order. A changing snapshot does not prove new production. The stale indication measures unchanged snapshots for at least 30 seconds or three polling intervals, whichever is longer. It does not infer source age or time zone.

## Remaining acceptance work

- Verify Windows 10 and 11 installations, upgrades, rollback and offline WebView2 on a Windows runner. No installer or supported build matrix has been certified here.
- Exercise the DBA preview, duplicate timestamps, SQL disconnects, overlapping viewers, latency and prolonged operation on isolated SQL Server. Check permissions separately on each object. Never test writes on production.
- This is a bounded display, not a historian. For the separate Dashboard see CONTINUOUS-HISTORY.md. Site-specific cursor validation, engineering units, user-defined precision, expected logging cadence and frozen live exports remain outstanding. Historical filters and exports remain separate.
- SQL login provisioning and elevated execution are outside the application. Current guidance assumes an existing login. Validate license persistence across reinstalls and verify expiry notifications before release.
