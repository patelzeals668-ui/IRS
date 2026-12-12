# Guided local SQL setup (Windows desktop)

The installed Windows service runs under NT SERVICE\PlantReport, not the interactive Windows account. The native desktop footer now offers **Local SQL setup**. The dialog discovers databases and tables on the local default SQL Server instance using shared memory (lpc:localhost). No SSMS is needed for this workflow.

1. Open Local SQL setup; choose a database.
2. Review suggested audit, alarm and batch tables, or select other approved tables.
3. Authorize selected tables and confirm the database permission changes. The interactive Windows account must already have SQL sysadmin rights.
4. In Data Explorer, connect to localhost with Windows authentication and test service access. Save the connection and configure approved history collection separately.

The dialog performs only fixed-principal login/user creation, CONNECT and object-level SELECT grants in a transaction. It does not grant sysadmin, change SQL authentication mode, store passwords, elevate Windows privileges, add a WebView2 native bridge, access remote instances, modify source records, or automatically change existing broader grants. Approval is a native desktop/SQL administrator action, not an application login permission. Use the SQL Server site's auditing for this administrative DDL. For remote or named instances, or when the operator is not SQL admin, the DBA must provision a dedicated read-only account or approve the site's setup separately.

## Required verification before release
- Build and test .NET/React on Windows; open the dialog on a test machine, confirm local database discovery.
- Verify cancelling changes nothing; test unauthorized Windows account, repeated execution and invalid/mismatched login/user.
- Verify selected table access from the actual Windows service, no access to an unselected table in a clean least-privilege fixture, no INSERT/UPDATE/DELETE permission, and existing SQL grants not silently broadened beyond approved objects.
- Test the existing installed UI, collection, reports and upgrade data preservation. This change does not yet automatically save a reporting connection, select all approved collectors or recover forgotten PlantReport admin accounts.
