# IRS System Technical Report

## 1. Executive overview

This project is a secure reporting and data-inspection system for industrial and plant SQL Server environments. In the codebase it is implemented as **PlantReport**, but for this report we refer to it as the **IRS System**. The system is designed to give plant operators, administrators, and auditors a safe way to review operational data without modifying the source systems.

The core value is simple: it reads from live SQL Server databases, identifies likely operational tables, generates filtered reports, previews data, and exports the results to PDF or Excel while preserving a tamper-evident audit trail. The design is intentionally read-only and security-focused.

The most important implementation points are visible in the project files:

- [README.md](README.md)
- [backend/src/PlantReport.Server/Program.cs](backend/src/PlantReport.Server/Program.cs)
- [backend/src/PlantReport.Server/Reports/ReportService.cs](backend/src/PlantReport.Server/Reports/ReportService.cs)
- [backend/src/PlantReport.Server/Endpoints/ReportEndpoints.cs](backend/src/PlantReport.Server/Endpoints/ReportEndpoints.cs)
- [backend/src/PlantReport.Server/Source/SourceCatalog.cs](backend/src/PlantReport.Server/Source/SourceCatalog.cs)
- [backend/src/PlantReport.Server/Explorer/SchemaExplorer.cs](backend/src/PlantReport.Server/Explorer/SchemaExplorer.cs)
- [backend/src/PlantReport.Server/Audit/AuditTrail.cs](backend/src/PlantReport.Server/Audit/AuditTrail.cs)
- [backend/src/PlantReport.Server/Licensing/LicenseService.cs](backend/src/PlantReport.Server/Licensing/LicenseService.cs)

## 2. Business purpose and problem solved

Plant and industrial environments often have SQL Server databases that hold:

- audit logs,
- alarms,
- batch or data-log tables,
- equipment telemetry,
- operational events and timestamps.

These systems are usually owned by another product or operational system. The challenge is that operational teams need reporting and diagnosis without risking data corruption or unauthorized changes. The IRS System solves that by acting as a secure read-only reporting layer.

Instead of giving users direct database access, the system:

- auto-discovers databases and tables,
- finds likely audit and alarms tables,
- applies date/user/text filters,
- shows previews in a controlled UI,
- exports polished reports as PDF or Excel,
- keeps a secure log of actions and access events.

## 3. Core features

### 3.1 Auto-discovery of machine databases

The system detects SQL Server databases that look like Beijer Data Collector (BDC) environments and lists their tables. This is handled by the source catalog layer in [backend/src/PlantReport.Server/Source/SourceCatalog.cs](backend/src/PlantReport.Server/Source/SourceCatalog.cs).

The app identifies databases and tables from system catalog metadata, then exposes them to the front end. It can also warn when a database looks like it contains operational event data such as `AuditLog` or `AlarmServer`.

### 3.2 Report engine for operational data

The app supports three report kinds:

- Audit trail
- Alarms
- Data log / batch

This is implemented through the report pipeline in [backend/src/PlantReport.Server/Reports/ReportService.cs](backend/src/PlantReport.Server/Reports/ReportService.cs) and exposed by the API in [backend/src/PlantReport.Server/Endpoints/ReportEndpoints.cs](backend/src/PlantReport.Server/Endpoints/ReportEndpoints.cs).

The backend does the following:

1. selects the table based on the report type,
2. detects time and user columns automatically,
3. builds a WHERE clause for date, user, and text filters,
4. performs pagination with SQL Server OFFSET/FETCH,
5. computes summary statistics,
6. returns both raw data and summary rows to the UI.

This allows users to generate a filtered view of large operational datasets without writing raw SQL.

### 3.3 Data Explorer

The app provides a no-SQL, point-and-click explorer for direct SQL Server connections. This is implemented in [backend/src/PlantReport.Server/Explorer/SchemaExplorer.cs](backend/src/PlantReport.Server/Explorer/SchemaExplorer.cs) and the endpoint group in [backend/src/PlantReport.Server/Endpoints/ExplorerEndpoints.cs](backend/src/PlantReport.Server/Endpoints/ExplorerEndpoints.cs).

Key functionality:

- connect to any SQL Server instance,
- use SQL or Windows authentication,
- list databases, schemas, tables, and columns,
- tick selected columns,
- preview the top 100 rows,
- export the selected dataset to PDF or Excel.

The system creates a read-only connection by setting `ApplicationIntent = ReadOnly` in the SQL connection string and wraps the query flow in read-only, transaction-safe execution patterns. This prevents accidental writes while allowing browsing and preview.

### 3.4 Secure user management and roles

User handling is centralized in [backend/src/PlantReport.Server/Auth/UserStore.cs](backend/src/PlantReport.Server/Auth/UserStore.cs). The system supports:

- administrator and viewer roles,
- hashed passwords,
- lockout after repeated failed sign-ins,
- disabled-user checks,
- cookie-based session authentication.

This is linked into the ASP.NET Core authentication configuration in [backend/src/PlantReport.Server/Program.cs](backend/src/PlantReport.Server/Program.cs), where cookie auth, session expiration, and principal validation are configured.

### 3.5 License and trial model

The system includes an ECDSA-verified license model and a 45-day trial flow. The licensing logic is in [backend/src/PlantReport.Server/Licensing/LicenseService.cs](backend/src/PlantReport.Server/Licensing/LicenseService.cs).

The key behavior is:

- trial starts on first run,
- the application behaves as read-only after expiry,
- preview still remains available,
- a valid signed machine-bound license restores full use,
- the system avoids lockout by design; it gracefully switches into restricted read-only mode.

### 3.6 Tamper-evident audit trail

Every important action is recorded in a hash-chained append-only audit trail through [backend/src/PlantReport.Server/Audit/AuditTrail.cs](backend/src/PlantReport.Server/Audit/AuditTrail.cs).

Each event includes:

- event ID,
- time stamp,
- username,
- action name,
- details,
- client IP,
- previous hash,
- current hash.

The hash chain makes tampering detectable. The app can verify the chain to determine whether the audit log is intact.

### 3.7 Export and report presentation

The report system supports PDF and Excel export using renderers implemented in:

- [backend/src/PlantReport.Server/Reports/PdfExporter.cs](backend/src/PlantReport.Server/Reports/PdfExporter.cs)
- [backend/src/PlantReport.Server/Reports/ExcelExporter.cs](backend/src/PlantReport.Server/Reports/ExcelExporter.cs)

Export content includes:

- table and report metadata,
- date filters,
- user and text filters,
- summary data,
- file hash for integrity,
- file naming based on database and timestamp.

## 4. System architecture

### 4.1 Front end

The UI is a React + TypeScript + Vite application under [frontend/src](frontend/src). The main shell is built around routing and session-aware page loading in [frontend/src/App.tsx](frontend/src/App.tsx).

Main screens include:

- Reports
- Data Explorer
- License
- Users
- Audit
- Settings

The front end communicates with the backend over `/api` endpoints and uses session state, license state, and site configuration to control access.

### 4.2 Back end

The backend is an ASP.NET Core application built in [backend/src/PlantReport.Server/Program.cs](backend/src/PlantReport.Server/Program.cs). It configures:

- authentication and authorization,
- cookie security,
- static file hosting,
- API endpoint mapping,
- exception handling,
- service registration.

The application runs as a Windows service by default and uses a local app-data directory for its persisted settings and audit database.

### 4.3 Local application data store

The system stores app-specific data in SQLite, including:

- users,
- settings,
- audit trail,
- license state,
- metadata.

This is implemented in the data layer and configured by the app paths and settings store classes under [backend/src/PlantReport.Server/Data](backend/src/PlantReport.Server/Data).

### 4.4 External data source

The system reads operational data from a separate SQL Server source. This keeps the reporting layer independent from the original BDC or industrial data source. It only reads the data and never replaces or modifies it.

## 5. Main working of the application

### 5.1 Setup flow

The first-time setup flow is handled in [frontend/src/pages/SetupPage.tsx](frontend/src/pages/SetupPage.tsx). The app checks whether setup is required and prompts for:

- site/plant name,
- administrator username,
- display name,
- password,
- confirmation password.

This creates the first administrator account and enables secure configuration of the system.

### 5.2 Login and access control

The app loads the user session and decides whether to show setup, login, or the main application window. If a session is invalid or expired, it redirects to login. The login workflow is enforced through cookie authentication and `OnValidatePrincipal` checks inside [backend/src/PlantReport.Server/Program.cs](backend/src/PlantReport.Server/Program.cs).

### 5.3 Report generation flow

1. The user selects a machine database.
2. The app calls `/api/databases` to load available databases.
3. The user chooses a report type: Audit Trail, Alarms, or Data Log.
4. For date-based reports, details are filtered by date/time, optional user, and free-text search.
5. The front end sends the request to `/api/reports/query`.
6. The backend identifies the correct table, builds the SQL with parameters, executes the query, and returns paged results plus summary data.
7. The browser renders the table and summary in the report UI.
8. The user can export the data as PDF or Excel.

### 5.4 Export flow

When exporting, the backend:

1. validates the requested format,
2. runs the report with a row cap depending on the format,
3. creates the export context,
4. invokes the PDF or Excel renderer,
5. calculates the SHA-256 hash,
6. writes the audit record,
7. sends the file back to the browser.

This makes export tamper-aware and auditable.

### 5.5 Data Explorer flow

1. User enters SQL Server host, port, database, and authentication details.
2. The backend tests the connection and stores the connection securely.
3. User selects a database, then a table.
4. The app lists columns and allows user-selected column set.
5. The preview request executes a read-only query with a row limit.
6. The selected rows are shown to the user.
7. Export can create a PDF or Excel package from the selected dataset.

### 5.6 Audit trail processing

Every workflow action is tracked through [backend/src/PlantReport.Server/Audit/AuditTrail.cs](backend/src/PlantReport.Server/Audit/AuditTrail.cs). This includes:

- sign-ins,
- failed login attempts,
- export actions,
- connection changes,
- settings changes,
- user administration actions.

The system later allows administrators to review or validate those records.

## 6. Security architecture

The project is designed with security as a first-class principle. Some of the most important controls are:

- cookies marked `HttpOnly` and `SameSite=Strict`,
- CSRF protection via a custom request header,
- strict HTTP security headers,
- read-only SQL connection intent,
- separate connection credentials stored encrypted per user,
- password hashing with ASP.NET Core identity hasher,
- lockout after repeated invalid logins,
- tamper-evident append-only audit logs,
- licensing with machine binding and expiry handling,
- service-level operation without requiring administrator rights on the host.

This makes the system far more secure than a direct end-user database dashboard.

## 7. Why this system is valuable

The key differentiator is that it brings operational reporting and secure data review to plant data without exposing the original system to write risk. In practical terms, this gives the organization:

- safer plant data analysis,
- better visibility into alarms and logs,
- faster troubleshooting,
- controlled reporting with no raw SQL required,
- compliance-friendly auditability,
- low operational risk.

## 8. USP (Unique Selling Proposition)

The primary USP of the IRS System is:

> Secure, read-only operational reporting for plant SQL Server data with automatic discovery, built-in audits, exportable reports, and a tamper-proof compliance layer.

In one sentence: it provides powerful plant reporting without changing the source system, while maintaining security, traceability, and operational safety.

This is stronger than a typical reporting tool because it combines:

- database auto-discovery,
- security-first design,
- read-only execution model,
- audit integrity protection,
- licensing lifecycle control,
- exports to printable and spreadsheet-friendly formats.

## 9. Conclusion

The IRS System is a modern secure reporting platform for industrial and plant data. It connects to SQL Server, identifies operational tables, builds user-friendly reports, supports point-and-click SQL Server exploration, exports final content, and keeps a traceable record of every action. The system is especially valuable in environments where source data must remain read-only and where compliance, auditability, and operational safety are critical.

Its true strength is not only data access, but controlled, safe, and defensible data visibility.
