# PlantReport 0.1.0 engineering report

**Assessment.** PlantReport is suitable for a controlled pilot for historical reporting from SQL Server. Its place in a plant is downstream of data acquisition. Beijer Data Collector (BDC) or another upstream system must acquire the signals and persist compatible records. The evidence supports report generation and data exploration. Mission-critical collection, live alarm annunciation, and safety functions require capabilities and qualification beyond this application.

![PlantReport desktop Reports screen showing machine selection, data log filters, a statistics panel, and PDF and Excel export controls](docs/images/plantreport-desktop.png)

*Figure 1. Direct capture of the running PlantReport Windows application. The operator has selected Data log / batch. The displayed query returned zero records for the selected filters. The screenshot illustrates the reporting workflow; it does not measure acquisition performance.*

## 1. Capabilities and data flow

| Engineering question | Finding |
| --- | --- |
| Which systems does it read? | The ASP.NET Core service connects to Microsoft SQL Server using Windows or SQL authentication. It recognizes BDC-style audit, alarm, and timestamped data-log or batch tables. Data Explorer also supports selecting columns from accessible SQL tables. |
| Which controllers and protocols does it support directly? | The reviewed application implements a SQL Server connection. No native driver was identified for a specific PLC or HMI model, OPC UA, Modbus TCP/RTU, EtherNet/IP, PROFINET, S7comm, BACnet, or MQTT. Device compatibility must be established for the upstream collector. |
| What triggers acquisition? | An operator requests discovery, preview, reporting, or export. The service queries records already in SQL. The desktop’s periodic health check monitors PlantReport availability and sends no controller scan requests. |
| Where do results go? | The React UI displays rows and summaries. QuestPDF and ClosedXML generate PDF and XLSX files. SQLite stores application users, settings, licensing, and audit records. The UI consumes authenticated HTTP endpoints. Scheduled CSV/JSON delivery and outbound broker publishing were not identified. |

For example, the Alarm report reads stored alarm history. Its successful execution establishes that PlantReport could query that history. Establishing that a current plant alarm was received requires evidence from the upstream alarm and collection systems. [SQL source configuration](backend/src/PlantReport.Server/Source/SourceSettings.cs) · [Report queries](backend/src/PlantReport.Server/Reports/ReportService.cs) · [Data Explorer](backend/src/PlantReport.Server/Explorer/SchemaExplorer.cs)

## 2. Limits, failure modes, and security

| Parameter | Implemented limit or default |
| --- | --- |
| Report preview | Up to 1,000 rows per page. Data-log summaries consider up to 12 numeric columns. |
| Data Explorer preview | 100 rows, with up to 2,000 characters per previewed text value. |
| Export | Default limits of 20,000 PDF rows and 200,000 XLSX rows, configurable through `PlantReport:MaxExportRows`. |
| SQL timeouts | Report connections use a 15-second connection timeout. The report command timeout defaults to 60 seconds and is configurable from 5 to 600 seconds. Explorer uses 10 seconds to connect and 30 seconds per command. |
| PLC timing | Tag count, minimum scan interval, register scaling, byte order, change-of-value delivery, and high-speed buffering belong to the upstream acquisition system. |

**Query cost can exceed the displayed row count.** One report can issue a count, a sorted page query, and a summary over all matching rows. Broad searches and simultaneous exports can consume SQL CPU, storage I/O, and service memory. Separate queries can also observe different sets of rows while BDC is inserting records. A safe concurrency limit and long-duration memory behavior have yet to be measured. [Report service](backend/src/PlantReport.Server/Reports/ReportService.cs) · [Export endpoints](backend/src/PlantReport.Server/Endpoints/ReportEndpoints.cs)

**An outage can leave a convincing but stale report.** After SQL connectivity recovers, operators can query the history that reached the database. No durable sample queue, replay checkpoint, or gap reconciliation was identified in PlantReport. A healthy local service can continue responding while the collector has stopped writing.

**SQL identity and network exposure need site-specific configuration.** The SQL connection models default to encryption enabled and `TrustServerCertificate=true`. The latter skips certificate identity validation. Read-only connection intent and generated SELECT statements support reporting, while actual SQL grants determine accessible data and privileges. Figure 1 illustrates the distinction: the reporting identity could enumerate a user-related table, even though the displayed query returned no rows. Limit the account to the plant data approved for reporting. [Source connection settings](backend/src/PlantReport.Server/Source/SourceSettings.cs) · [Explorer connection defaults](backend/src/PlantReport.Server/Explorer/ExplorerModels.cs)

PlantReport provides password hashing, account lockout, role checks, cookie authentication, CSRF protection, encrypted stored SQL credentials, and a hash-chained audit trail. Fresh installations bind HTTP to loopback. Existing LAN deployments can retain broader bindings and require review of remote transport security. Audit hashes help verify exports, and protected off-host backups improve the independence of that evidence. [Server security configuration](backend/src/PlantReport.Server/Program.cs) · [Audit implementation](backend/src/PlantReport.Server/Audit/AuditTrail.cs)

## 3. Deployment and production readiness

| Area | Engineering assessment |
| --- | --- |
| Development | Building uses the .NET 10 SDK, Node 22, Vite, and Inno Setup. The release script compiles the React UI and publishes both Windows applications as self-contained x64 binaries. |
| Installation | The installer targets x64 Windows builds from 10.0.19045. It includes the offline Microsoft WebView2 prerequisite. Customers launch `PlantReport.exe` from Windows. The desktop and service use loopback TCP 5080 by default, and the service needs outbound access to its SQL instance. |
| Permissions and storage | Setup requires administrative rights. Operators run the desktop under their normal account. The service runs as `NT SERVICE\PlantReport`. Application data defaults to `%ProgramData%\PlantReport`, and each desktop user has a separate WebView2 profile in LocalAppData. |
| Unattended recovery | Windows Service Control Manager provides delayed automatic startup and two restart attempts at 60-second intervals. The desktop checks listener ownership, readiness, and version and provides Retry and Exit. Windows event logging and application audit records cover different operational and user events. |
| Verification | Debug and Release each passed 65 automated tests. Synthetic SQL integration covered reporting, Data Explorer, authorization, audit integrity, and hashes of PDF/XLSX responses. Desktop automation verified rendering, sign-in, window restoration, and rejection of an unregistered listener. |
| Outstanding qualification | Native Save As opened with the expected filename. Completion, cancellation, and final native file hashes still require verification. Clean installation, prerequisite installation, legacy upgrade, rollback, uninstall, and a representative 24/7 soak also remain release checks. The 0.1.0 PlantReport installer is unsigned. |

The self-contained build removes the need for a customer SDK. It does not establish that a particular IPC image, endpoint-security policy, SQL topology, or operator account has passed commissioning. [Release script](scripts/build-release.ps1) · [Installer](installer/PlantReport.iss) · [Verification record](docs/DESKTOP-MIGRATION.md)

## 4. Industrial suitability

Historical maintenance, batch review, and operator-requested exports are appropriate pilot uses. Continuously available plant reporting requires measured capacity and an agreed maximum data age. The primary live-system risk is indirect: expensive report queries on shared SQL infrastructure can delay BDC writes. No direct PlantReport polling path to a PLC was identified. Acceptance should therefore measure collector write latency under reporting load as well as the time an operator waits for a report.

## 5. Commissioning priorities

1. **Restrict network and SQL access.** Permit the reporting host to reach the required SQL endpoint. Grant read access only to approved data. Deploy a trusted SQL certificate, enable validation, and use HTTPS for any authorized remote UI access.
2. **Load-test the shared database.** Use a production-sized copy and representative date ranges. Measure collector insert latency, report latency, SQL I/O, and peak service memory during overlapping exports. Reduce limits or move reporting to a replica if collection targets are missed.
3. **Monitor freshness separately.** Check an upstream heartbeat or the latest expected record for each machine against its production schedule. Include disk space, SQL connectivity, and repeated service restarts in plant monitoring.
4. **Qualify the exact installer and IPC image.** Test cold boot, SQL interruption and recovery, standard-user operation, native export hashes, and multi-day operation. Rehearse upgrade and rollback with copies of the database, key ring, license state, and configuration. Verify publisher signing before commercial distribution.
5. **Qualify the collector for field requirements.** Test the actual controller models, firmware, sampling rates, quality flags, outage buffering, and replay behavior upstream. PlantReport already integrates directly with Windows Service Control Manager, so an additional service wrapper such as NSSM provides no required deployment function here. [Deployment and recovery guide](docs/DEPLOYMENT.md)
