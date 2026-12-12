# PlantReport

See [continuous collection and trial limits](docs/CONTINUOUS-HISTORY.md) for the service-backed Dashboard.

Industrial live SQL monitoring, local history and PDF/Excel reporting for manufacturing sites, including food, packaging, pharmaceuticals and other plants. Existing PLC/HMI/SCADA/data-collector software remains responsible for writing source measurements. PlantReport reads approved SQL tables and does not replace or modify the PLC or data collector. Beijer-specific reports remain supported.

See [production engineering and Windows compatibility](docs/PRODUCTION-COMPATIBILITY.md) for the current qualification limits and release matrix.

Windows users launch **PlantReport** from the Start menu. The native window embeds the existing React application with Microsoft Edge WebView2 and connects to the local PlantReport Windows service.

## Features (v0.1)

- **Auto-discovery** of machine databases (e.g. `CHTQ007`) and their tables on a SQL Server instance.
- **Reports**: Audit Trail (`AuditLog`), Alarms (`AlarmServer`), Data Log / Batch (any table with a timestamp, e.g. `BatchHeader_00`).
  Filter by date range, user and text; on-screen preview with paging and summaries.
- **Data Explorer**: connect to any SQL Server (SQL or Windows auth), browse Server → Database → Table → Columns,
  tick columns, preview the top 100 rows and export to PDF/Excel. No SQL to write; read-only by construction.
  Passwords are RSA-OAEP encrypted in the browser and stored AES-256 encrypted per user.
- **Export** to PDF (A4, auto landscape, page numbers) and Excel (typed cells, filters, frozen header).
- **Users and roles**: Admin / Viewer, hashed passwords, lockout after 5 failed sign-ins.
- **Tamper-evident audit trail** of everything done in PlantReport (sign-ins, exports with SHA-256 of the file, setting changes),
  hash-chained, append-only, with a one-click integrity check.
- **Licensing**: 45-day trial, then an ECDSA-signed license key bound to the machine. On expiry the app becomes
  read-only (preview still works) instead of locking users out.
- **Secure by default**: runs as a Windows service under a virtual service account (`NT SERVICE\PlantReport`),
  read-only SQL connection intent, warnings when the SQL login has write rights, encrypted stored credentials,
  CSRF protection, strict security headers. No "Everyone Full Control", no "Run as administrator".

## Architecture

| Part | Tech |
| --- | --- |
| Server | ASP.NET Core (.NET 10), Windows Service, Dapper + Microsoft.Data.SqlClient, QuestPDF, ClosedXML |
| App data | SQLite file in `%ProgramData%\PlantReport` (users, settings, audit trail, license) |
| Desktop | WPF (.NET 10), `PlantReport.exe`, and the Microsoft Edge WebView2 Evergreen Runtime |
| UI | React + TypeScript + Vite + Mantine, served by ASP.NET Core on loopback port 5080 by default |
| Installer | Inno Setup, built by GitHub Actions on Windows |

```
backend/                       .NET solution (PlantReport.sln)
  src/PlantReport.Desktop      WPF window, WebView2, service readiness, native export saving
  src/PlantReport.Server       API, reports, Data Explorer, exports, auth, audit, licensing
  src/PlantReport.Licensing    License format (sign/verify) and machine code
  tools/PlantReport.LicenseTool  Vendor CLI to generate keys and issue licenses
  tests/PlantReport.Tests      xUnit tests
frontend/                      React UI (builds into backend/src/PlantReport.Server/wwwroot)
system-database/               SQL Server seed scripts, read-only login script, dev docker-compose,
                               SQLite application-database schema (see system-database/README.md)
installer/                     Inno Setup script
```

## Development

Requirements: .NET 10 SDK, Node 22, a SQL Server (Docker works).

```bash
# 1. Sample SQL Server with a synthetic CHTQ007 database
export MSSQL_SA_PASSWORD='<your-password>'
docker compose -f system-database/docker-compose.yml up -d
docker exec -i plantreport-mssql /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -v DbName=CHTQ007 -i /seed/seed-sample-db.sql

# 2. UI
cd frontend && npm ci && npm run build && cd ..

# 3. Server (http://localhost:5080, data in ./.devdata)
ASPNETCORE_ENVIRONMENT=Development dotnet run --project backend/src/PlantReport.Server --no-launch-profile
```

For UI hot reload run `npm run dev` in `frontend/` (proxies `/api` to port 5080) and open http://localhost:5173.

For desktop development on Windows, use two PowerShell terminals from the repository root after building the React UI.

```powershell
# Terminal 1
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project backend/src/PlantReport.Server --no-launch-profile

# Terminal 2
dotnet run --project backend/src/PlantReport.Desktop -- --development
```

The Debug-only development option uses the standalone backend and a separate WebView2 profile. Rebuild the React bundle to see changes in the desktop host. The Vite hot-reload workflow remains available in a browser.

When port 5080 is in use, pass `-- --urls http://localhost:15080` to the backend command and set `$env:PLANTREPORT_DESKTOP_DEVELOPMENT_PORT = '15080'` in the desktop terminal. The Debug launcher uses a separate profile for that port.

On first start, open the app from the server itself to create the administrator. Add a SQL Server connection in **Data Explorer** and select the same connection in **Reports**. Saved connections are private by default. An administrator can explicitly share one of their connections in **Settings → Shared reporting sources**.

See [architecture](docs/ARCHITECTURE.md), [security](docs/SECURITY.md), and [verification](docs/TESTING.md).

Checks: `dotnet build backend/PlantReport.sln`, `dotnet test backend/PlantReport.sln`, `cd frontend && npm run lint && npm run build`.

## Release

`.\scripts\build-release.ps1 -Version 0.1.0` on Windows produces the installer and SHA-256 checksum in `artifacts/`. Tagged CI builds upload both files.
See [deployment](docs/DEPLOYMENT.md), [licensing](docs/LICENSING.md), and [desktop migration and verification](docs/DESKTOP-MIGRATION.md).
