# PlantReport verification

## Build and unit tests

Run from the repository root in PowerShell.

```powershell
dotnet build backend/PlantReport.sln -c Release
dotnet test backend/PlantReport.sln -c Release --no-build
Set-Location frontend
npm run lint
npm run build
```

Release avoids the Debug binary lock when another local backend is running. The registry tests cover existing personal connections, sharing and revocation, cross-user visibility, authorized defaults, encrypted storage and the migration of a legacy site source.

## SQL acceptance fixture

Use an isolated, disposable SQL Server and seed the synthetic CHTQ007 database using `system-database/seed-sample-db.sql`. The seed replaces the database named in its `DbName` argument. Create a test-only SQL login named `fixture_reader` with read access to CHTQ007. Keep its password in `PLANTREPORT_TEST_SQL_PASSWORD` in the terminal running the test.

Start a separate backend with the built UI and a fresh application data directory.

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:PlantReport__DataDir = Join-Path (Get-Location) 'artifacts/sql-acceptance-appdata'
dotnet run --project backend/src/PlantReport.Server -c Release --no-launch-profile -- --urls http://127.0.0.1:16080
```

In another terminal run the following. The default SQL port is 15433. Override it with `PLANTREPORT_TEST_SQL_PORT` for your isolated instance.

```powershell
node scripts/test-sql-integration.mjs
```

The test creates synthetic application users, adds and updates a saved connection, tests ownership and sharing, runs Explorer previews and three controlled reports, and writes eight PDF and Excel exports with checked response and audit hashes. To check disconnect and recovery, stop or pause only the fixture SQL Server, run `node scripts/test-sql-integration.mjs unavailable`, restart it, and run `node scripts/test-sql-integration.mjs recover`. Run `recover` again after restarting the app with the same data directory. Capture SQL row counts and ordered content hashes before and after to check the source for changes.

## Observed results

- The Release solution build and all 67 unit tests passed. The frontend build passed with a large-chunk warning. Lint completed with an existing React warning in `App.tsx`.
- The production React bundle loaded in Edge. Browser sign-in exposed the Explorer connection in Reports, ran a report and displayed CHTQ007 in Explorer. API verification exercised table and column discovery, filtered preview, update, default selection and denied cross-user access before sharing and after revocation.
- The SQL Server 2022 fixture produced eight exports. All eight response hashes matched the files and their audit events. Audit chain verification succeeded. The workbooks contained 1,810 Audit Trail, 334 Alarm, 3,000 Batch and 1,810 Explorer records. Workbook counts, sampled values and typed timestamps matched direct SQL queries, and the sampled PDF values matched the same SQL rows. The ordered SQL content hashes for the three fixture tables matched before and after.
- Pausing the SQL fixture returned a sanitized 504 with a trace identifier. Discovery recovered after the fixture resumed and the SQL client retry window cleared. Restarting the backend with the same SQLite data and key ring preserved the fixture login, updated connection and default.

## Coverage boundaries

The synthetic SQL test verifies SQL Server authentication and the Beijer fixture layouts. A production AlarmServer or BatchHeader schema, a PlantLogger schema, Windows integrated authentication against a real SQL deployment, and an installer upgrade under the installed virtual service account require their respective test environments. Timestamp ties on keyless tables can have unstable ordering. The test fixture tables have primary keys.
