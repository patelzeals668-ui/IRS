# Installation Guide

## 1. Overview

This guide explains how to install and configure the IRS System (PlantReport) on a Windows server that can reach the source SQL Server databases.

PlantReport opens in a native Windows window. Its Windows service provides read-only operational reporting, database exploration, exports, audit logging, and user management.

## 2. System requirements

### Minimum requirements

- Supported x64 Windows 10 22H2 or Windows 11
- Access to the SQL Server instance hosting the operational databases
- Local administrative rights for installation
- SQL Server login or Windows service account permissions to read the target databases

### Recommended environment

- SQL Server instance reachable from the application server
- One dedicated site/server per plant or installation

### Software requirements

- The installer includes the .NET runtimes and provisions the Microsoft Edge WebView2 Evergreen Runtime when required.

## 3. Installation steps

### Step 1: Copy the installer to the target server

Place the packaged installation file on the Windows server that has network access to the SQL Server instance.

Typical file name:

```text
PlantReport-Setup-<version>.exe
```

### Step 2: Run the installer

Run the setup file as an administrator.

The installer performs the following actions:

- copies the application to `C:\Program Files\PlantReport`
- creates a Windows service named `PlantReport`
- configures the service to run under the virtual Windows service account `NT SERVICE\PlantReport`
- grants the service account only the access needed to its own app data folder
- binds the service to loopback on port `5080` for a new install
- starts the Windows service automatically

### Step 3: Launch PlantReport

Select **Open PlantReport** in the Start menu or use the optional desktop shortcut. Use your normal Windows account. For an intentionally configured LAN deployment, see [Deployment](docs/DEPLOYMENT.md).

## 4. First-time setup

On first launch, the system prompts for initial administrator setup.

Important:

- complete first-time setup in the PlantReport desktop window on the service machine

Create:

- site or plant name
- administrator username
- display name
- password (minimum 8 characters)
- confirm password

Once submitted, the administrator account is created and the application is ready for configuration.

## 5. Configure the SQL Server connection

After login, go to:

- Settings
- SQL Server connection

Enter the server information required to reach the source databases, for example:

```text
localhost\SQLEXPRESS
```

or a named SQL Server host.

Then test the connection.

The system checks:

- whether the server is reachable,
- whether the provided credentials or service account can authenticate,
- whether the login has write rights or only read permissions,
- whether the target database is accessible.

## 6. Recommended SQL Server permissions

The application is designed to be read-only. Use the least privilege model.

### Option A: Windows authentication (recommended)

Grant the Windows service account read access to each relevant database.

```sql
CREATE LOGIN [NT SERVICE\PlantReport] FROM WINDOWS;
-- for each machine database:
USE [CHTQ007];
CREATE USER [NT SERVICE\PlantReport] FOR LOGIN [NT SERVICE\PlantReport];
ALTER ROLE db_datareader ADD MEMBER [NT SERVICE\PlantReport];
```

This is the preferred method when the SQL Server is on the same machine or is reachable using Windows security.

### Option B: SQL Server authentication

If the system uses a SQL login instead of Windows authentication, create a login with only `db_datareader` rights on the relevant databases.

The application warns if the connection user has write permissions, because the system is intentionally a reporting and inspection tool and should not modify source data.

## 7. User and role setup

After setup, the administrator can manage users under the Users section.

Available roles include:

- Admin
- Viewer

### Admin

Admins can:

- manage users,
- update settings,
- review audits,
- configure SQL connections,
- manage licensing.

### Viewer

Viewers can generally:

- run reports,
- preview data,
- export reports,
- inspect read-only operational information.

## 8. Application data and backups

The application stores its own local data under:

```text
C:\ProgramData\PlantReport
```

This folder contains:

- the SQLite application database,
- encryption keys,
- settings,
- audit data,
- licensing-related data.

### Backup recommendation

Back up the full `C:\ProgramData\PlantReport` directory regularly.

Important:

- the `keys` folder protects stored encrypted credentials,
- restoring the database without the matching keys may require re-entering stored SQL credentials.

## 9. License and trial model

The system supports a trial period and licensed operation.

### Trial mode

- 45-day trial starts on first successful administrator setup
- trial status is shown in the UI
- Excel exports carry a trial notice; PDFs do not. Exports remain subject to the read-only behavior after expiry.

### Licensed mode

Once a valid license is installed:

- the product continues with full functionality,
- the license is checked against the machine identity,
- expired or invalid licenses trigger read-only behavior instead of blocking the system entirely.

## 10. Run and verify the system

After installation and configuration:

1. confirm the Windows service is running,
2. launch **Open PlantReport** from the Start menu,
3. log in with the administrator account,
4. navigate to Settings and validate the SQL Server connection,
5. test a report using the machine database list,
6. verify exports to PDF and Excel work,
7. confirm user access and audit logging are functioning as expected.

## 11. Upgrade procedure

To upgrade the application:

1. Back up the full data directory and service configuration, and close PlantReport in all Windows sessions.
2. Run the newer installer in the original directory. Setup stops the service, replaces the binaries, and starts and checks the service.
3. Launch PlantReport and verify the data, license, configuration and audit trail.

See [Deployment](docs/DEPLOYMENT.md) for rollback and recovery.

## 12. Uninstall

You can uninstall the application from Windows Settings.

The data folder under:

```text
C:\ProgramData\PlantReport
```

is retained by default, so reinstalling or restoring the system can reuse the existing configuration and audit state.

## 13. Troubleshooting

### Service does not start

Check:

- the Windows service state in Services.msc,
- Event Viewer application logs,
- whether the system has access to the data folder,
- whether SQL Server connectivity is available.

### Cannot connect to SQL Server

Verify:

- the server name and port are correct,
- the SQL Server service is running,
- firewall rules allow the connection,
- the selected login has read access,
- the SQL Server instance accepts the chosen authentication mode.

### First-time setup blocked

The app requires setup from the server itself for security reasons.

Launch **Open PlantReport** from the Start menu on the machine hosting the service.

### License or trial warnings

Check the License page in the app and confirm:

- the system clock is correct,
- the license is valid for this machine,
- the installation has not passed the trial expiration window without a valid key.

### Export fails

Verify:

- the SQL server is reachable,
- the selected report/table is valid,
- the database contains data matching the requested filters,
- the app is not in read-only expired mode unless that is expected.

## 14. Security recommendations

- keep the application server in a restricted network segment,
- limit administrative access to trusted users,
- use the least-privilege SQL login or Windows service account,
- do not grant write access to reporting accounts,
- back up the application data folder regularly,
- monitor the audit trail for unusual behavior,
- keep the server clock synchronized.

## 15. Final checklist

Before production use, confirm all of the following:

- [ ] the service is installed and running
- [ ] the desktop window loads from the local service
- [ ] initial admin account was created
- [ ] SQL Server connection test passes
- [ ] least-privilege database permissions are in place
- [ ] reports can run successfully
- [ ] PDF and Excel export work correctly
- [ ] audit logging is active
- [ ] a backup of `C:\ProgramData\PlantReport` exists

## 16. Summary

The IRS System installation is straightforward when performed on the server that can reach the plant or industrial SQL Server. The key success factors are:

- installing on the correct server,
- granting read-only database access,
- setting up the first administrator account,
- validating the SQL Server configuration,
- maintaining a proper backup of the application data directory.

This ensures the application performs secure, read-only operational reporting while preserving auditability and operational safety.
