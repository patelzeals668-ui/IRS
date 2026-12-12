# PlantReport architecture

PlantReport is a modular monolith. ASP.NET Core serves the React application and owns authentication, licensing, authorization and composition. The WPF desktop host displays the same application through WebView2. Both use the same backend and installer. The design follows Microsoft's guidance on [common web application architectures](https://learn.microsoft.com/en-us/dotnet/architecture/modern-web-apps-azure/common-web-application-architectures) and [architectural principles](https://learn.microsoft.com/en-us/dotnet/architecture/modern-web-apps-azure/architectural-principles).

## Original Reports failure

Explorer used the SQLite `ExplorerConnections` table, resolved by owner and connection ID, with the `PlantReport.ExplorerPassword.v1` encryption purpose. Reports loaded the separate `Settings['source.connection']` record through `SourceSettingsStore`, with the `PlantReport.SourcePassword.v1` purpose. Settings edited that site-wide record. Reports failed during database discovery when that record was absent, even when Explorer had a successful saved connection. Each module also built its own SQL connection string.

## Source lifecycle

- The registry retains the `ExplorerConnections` table as the authoritative record and preserves existing IDs, owners and protected passwords. Startup migrates an existing site-wide source to the reserved `site-source` ID in one SQLite transaction, including its timeout and previous site-wide access. Migration removes the obsolete Settings record after storing the replacement. Back up the SQLite database and associated key ring together before upgrading. Rolling back to the older application requires restoring that backup for the old Settings record.
- Explorer manages connection creation, testing, updates, deletion and default selection. SQL Server and Windows authentication use the same connection factory. An administrator can share or revoke one of their registered connections in Settings. Sharing grants all authenticated app users access through the stored SQL identity. The existing site-source form edits its reserved shared registry record. Personal records remain private until explicitly shared.
- Reports discovers sources from the same registry and passes the selected ID on discovery, query and export. Per-user defaults are checked against current visibility. An existing caller that omits an ID uses the authorized default, legacy site source or first visible source, in that order. A request for a missing or invisible ID returns the same 404. No credentials are copied when a personal source is selected or shared.

## Boundaries

| Area | Responsibility |
| --- | --- |
| Endpoints and React | HTTP and workflow state, session and source authorization, licensing and request validation |
| Source and SQLite | Registry, authorization predicates, legacy migration, encrypted credentials and shared SQL connection factory |
| Explorer | Generic SQL Server discovery, column validation, bounded previews and extracts |
| Reports | Industrial layout detection, report filters, paging, report results and export context |
| Reporting exports and Audit | QuestPDF and ClosedXML rendering, file SHA-256, export audit events and audit verification |
| Desktop and installer | WebView2 host, Windows Service and installation lifecycle |

## Adapter contracts

`IIndustrialReportAdapter` receives catalog metadata and returns supported report kinds and source tables. The Beijer adapter matches AuditLog and AlarmServer by table name and typed columns. Batch options require a BatchHeader table with a typed timestamp and batch identifier. The development seed models the observed AuditLog layout. AlarmServer and BatchHeader layouts are synthetic approximations, so production layout compatibility requires confirmation. Timestamped tables that meet the generic data-log mapping appear as data logs. Explorer provides generic extraction, including views, through its own workflow.

No PlantLogger schema was present in the repository. A PlantLogger adapter needs a verified schema dump and a read-only credential or approved fixture with representative data. The mapping must specify table identifiers and keys, timestamp types and time-zone rules, filters, relationships, null semantics, status codes and engineering units, together with sample rows and expected reports. Register the adapter only after verifying these mappings.
