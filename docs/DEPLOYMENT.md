# Deployment

Back up the application SQLite database and its Data Protection key ring as a set before upgrading. The first start migrates any legacy site-wide SQL settings into the shared registry. Existing personal Explorer connections keep their IDs and owners. Administrators can share a connection from Settings after confirming its SQL grants and TLS configuration. See [architecture](ARCHITECTURE.md) and [security](SECURITY.md).

## Install and launch

Run the x64 `PlantReport-Setup-<version>.exe` on a supported Windows 10 22H2 or Windows 11 machine that can reach the BDC SQL Server. Setup requires local administrator rights and includes the self-contained .NET runtimes and Microsoft’s offline WebView2 Evergreen prerequisite. Setup provisions the WebView2 Runtime machine-wide when needed. [Microsoft WebView2 deployment guidance](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution)

Start **Open PlantReport** from the Start menu or select the optional desktop shortcut during installation. The launcher is normally at `%ProgramFiles%\PlantReport\Desktop\PlantReport.exe`. Run it under the user’s normal Windows account. Create the first administrator on the service machine, then test the connection under **Settings → SQL Server connection**.

The `PlantReport` service runs as `NT SERVICE\PlantReport` with delayed automatic startup and configured restart recovery. The desktop waits for Windows to report that the service owns the IPv4 loopback listener, checks `/api/health` for readiness and version, then loads the bundled React UI from `http://127.0.0.1:5080/`. The shell checks the listener again as the window uses it and monitors service readiness in the background. Closing the window leaves the service running. A launch from the Start menu uses the same application users and permissions as browser deployments.

## Network and SQL Server

New installs bind to loopback on TCP 5080. If the previous deployment used the old installer’s firewall option, setup retains the listener and rule. Setup also preserves customized `appsettings.json` and existing ASP.NET Core configuration overrides. An unchanged legacy config without the previous firewall rule is switched to loopback, with the original file saved as `appsettings.json.pre-desktop`.

For an intentional LAN deployment, an administrator can configure an additional specific LAN endpoint or an HTTPS reverse proxy. Preserve IPv4 loopback port 5080 for the desktop client. For example, set `Urls` in the service’s `appsettings.json` to `http://localhost:5080;http://192.0.2.10:5080`, substituting the host’s private address. Restart the service and scope any firewall rule to authorized networks. Use HTTPS for remote sign-ins. The installer adds no inbound rules. PlantReport users authenticated through WebView2 and users in an external browser have separate browser profiles.

Use a dedicated SQL identity with `SELECT` grants only on approved machine
tables or reporting views. Do not use broad `db_datareader` membership or
grant access to user, credential, or password-reset tables. Have the site DBA
verify both permitted reporting queries and denied reads against unrelated
tables. Local Windows authentication can use `NT SERVICE\PlantReport`;
remote Windows authentication may use the domain computer account. See
[Production SQL scope](production-sql-scope.md) for deployment restrictions.

## Storage and backup

| Location | Contents |
| --- | --- |
| `%ProgramData%\PlantReport` or the configured `PlantReport:DataDir` | SQLite database, key ring, trial and license state, settings and audit trail |
| `%LocalAppData%\PlantReport\Desktop` | Per-user WebView2 profile and window placement |
| `%LocalAppData%\PlantReport\Development` | Separate desktop development profile |
| `%ProgramFiles%\PlantReport` | Service, static UI, desktop binaries and service configuration |

Stop the service before taking a file-level backup. Back up the complete data directory, installation configuration, and any service configuration overrides. Keep the same Windows machine and service identity when restoring DPAPI-protected credentials and a machine-bound license. Use a separate secure backup location.

## Upgrade and rollback

1. Back up the deployment and retain the working installer. Close PlantReport in all Windows sessions.
2. Run the new installer over the original installation directory. It checks prerequisites, stops the service and waits for the stop, updates both components, then starts the service and verifies readiness. Setup keeps the original service name, identity, and persistent data.
3. Launch as a standard user. Verify the license and machine code, sign-in, SQL connection, audit integrity and exports.
4. If setup cannot finish, review its log and the Windows Application and System event logs. Repair with the same new installer after resolving the error. To return to the previous version, stop and uninstall the newer version, reinstall the previous package to the original directory, and restore the pre-upgrade configuration and data snapshot while the service is stopped. Restart and verify the previous version. Restoring the snapshot discards changes made since it was taken.

Use **Settings → Apps → Installed apps → PlantReport → Uninstall** to remove the service, binaries and shortcuts. The application data and WebView2 profile are retained. Permanent data deletion is a separate administrative action after verifying the backup and stopping the service. WebView2 is a shared Microsoft component.

## Troubleshooting

| Symptom | Action |
| --- | --- |
| Service stopped or unavailable | Open Services and check `PlantReport`. Ask an administrator to start it. Use **Retry** in the desktop window after the service becomes ready. |
| Service starts and stops or port 5080 is unavailable | Inspect the Windows **Application** and **System** logs, data directory ACLs, and listener configuration. Check the owning process with `Get-NetTCPConnection -LocalPort 5080 -State Listen`. |
| Version mismatch | Repair with the setup package for the intended version. Upgrade the service and launcher together. |
| WebView2 missing or startup fails | Repair setup or install the Microsoft x64 Evergreen Runtime and retry. Check user profile access and enterprise WebView2 policies. |
| Export fails after Save As | Check write access, free space and file locks in the selected directory. Compare the saved file’s SHA-256 with the corresponding export audit record. |
| Installer failure | Use the automatically generated Setup log or pass `/LOG="C:\path\PlantReport-setup.log"` to the installer. |

## Build and release

From the repository root on Windows with .NET 10 SDK, Node 22 and Inno Setup 6.3 or later:

```powershell
dotnet build backend/PlantReport.sln
dotnet test backend/PlantReport.sln
.\scripts\build-release.ps1 -Version 0.1.0
```

The release script stages the frontend separately, builds and tests the solution, publishes self-contained win-x64 outputs, verifies the Microsoft prerequisite signature, compiles setup, and writes the installer and SHA-256 file under `artifacts`. Use `-InnoCompiler` for a nonstandard ISCC path or `-WebView2Installer` to supply a previously downloaded, Microsoft-signed x64 Evergreen Standalone Installer. Neither customer Node.js nor the .NET SDK is required. The vendor license tool is built with the solution and excluded from the installer.

For Authenticode, set `PLANTREPORT_SIGNING_THUMBPRINT` and make the signing certificate and private key accessible in the release runner’s current-user certificate store. Set `PLANTREPORT_SIGNTOOL` if the Windows SDK’s SignTool is outside the standard locations. For tagged GitHub builds, set the thumbprint in repository secrets. A trusted release runner with access to the key can be selected with `PLANTREPORT_WINDOWS_RELEASE_RUNNER`. The script verifies each PlantReport signature and its timestamp before
moving the finished installer into the artifact folder. Use
`-RequireSigned` for every commercial build; tagged CI builds already require
it and emit a verified artifact only after the signed installer smoke test.
See the [commercial pilot runbook](COMMERCIAL-PILOT.md) for the clean Windows
reboot, cold restore and site acceptance checks.
