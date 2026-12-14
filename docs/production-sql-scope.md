# Production SQL access

PlantReport uses two independent boundaries: the customer's SQL login grants only
`SELECT` on reviewed reporting objects, and a deployment-owned application
allowlist restricts discovery and data routes to the exact approved objects.
A read-only connection string alone does not protect customer data.

Before starting a non-development deployment, an authorized installer adds this
configuration to the service's active appsettings.json or equivalent .NET
configuration source. Back up the current config, preserve other settings, and
restart the PlantReport service after the edit. Do not put SQL passwords here.

```json
{
  "PlantReport": {
    "ApprovedReportingSources": [
      {
        "Server": "tcp:sql-plant.example.com,1433",
        "Database": "MachineReporting",
        "Schema": "reporting",
        "Table": "ApprovedMachineReadings"
      }
    ]
  }
}
```

- `Server` matches the saved SQL data source including instance or port, ignoring
  case. Database, schema and object spelling must match SQL catalog case. List one
  entry per approved table/view. No wildcards. Origins with no matching approval
  cannot be connected to by PlantReport. No entries means no production SQL reads.
- The only unrestricted path is a non-service **Development** run, intended for a
  local disposable fixture. A Windows service enforces the policy even if the
  server is misconfigured with the Development environment.
- Use a dedicated SQL or Windows principal and confirm its actual remote identity.
  For remote SQL via a Windows virtual service account, the DBA must verify which
  principal the SQL host sees; do not assume it is the local service account name.
  Prefer encrypted SQL with a trusted certificate. Do not grant database-wide
  read or write, db_owner or sysadmin. Avoid broadly privileged group membership.
- Ask the DBA for a reporting view containing only authorized rows and columns.
  Review ownership chaining, dependencies, sensitive fields and cross-database
  access before granting SELECT. Never approve identity or credential stores.
  [A grant template](../scripts/sql/configure-single-reporting-view.example.sql)
  stipulates a dedicated principal and one view.
- Validate with the exact service login on the demo machine: test an approved
  browse, preview, report and collection, and verify unauthorised database/table,
  credentials and metadata are inaccessible even when requested directly.
  Showing only approved sources is not a substitute for SQL-native grants.
- Removing an approval stops new application reads after service restart and hides
  its archived records without deleting them. Apply local filesystem ACLs and an
  approved retention/disposal policy to archived data and backups.

### Diagnose “No access” without changing permissions

In Data Explorer, open the saved connection's menu and choose **Access
diagnostics**. Only administrators can run this check. Enter the approved
database and optionally its schema and table/view. Names can be entered even
when SQL does not list them in Data Explorer.

- **SQL login** identifies the account SQL actually accepted. The identity
  probe reads only that identity; if the initial identity-only probe is
  unavailable, a successful connection to the approved database also
  confirms the identity.
- **Database access** confirms that the saved connection can open the
  selected database. An unapproved database is skipped without probing it.
- **Table read** confirms SQL allows a read from the selected approved object.
  An empty table still passes. The check returns no table values, and never
  grants rights or changes data.

Give the site's DBA the failed stage and sanitized error code, not a password.
An allowlist approval and a SQL Server read grant are separate requirements.
