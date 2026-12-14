# Commercial release and one-machine pilot

A signed setup executable is a release artifact, not evidence that the site's
data pipeline is qualified. Release only after the checks below pass against
the exact installer SHA-256. Never use a customer machine for the destructive
recovery rehearsal.

## 1. Build and identify the package

On the trusted Windows build host, configure the approved signing certificate
in the runner's certificate store and configure SignTool as described in
[Deployment](DEPLOYMENT.md). Do not put private keys, PFX passwords or license
signing keys in Git, CI logs or installer artifacts.

```powershell
.\scripts\build-release.ps1 -Version 1.2.3 -RequireSigned
Get-FileHash .\artifacts\PlantReport-Setup-1.2.3.exe -Algorithm SHA256
```

Build and review each architecture independently. The normal local build can
still produce an **unsigned trial** when no signing key is configured; never
ship such a build as a commercial installer. Tagged CI builds require a valid,
timestamped installer signature, then recheck the same trusted signer and
checksum before clean-install smoke tests. Use the verified artifact rather
than the verifier's input candidate. Establish the expected signer from a
trusted channel, not an untrusted download alongside the executable.

## 2. Qualify in a clean Windows VM

Use a disposable VM per supported Windows version/architecture. Run in a
native, elevated PowerShell session. Record the installer hash, Windows build,
test timestamp and evidence. Verify first launch and offline installation
with network disabled and the Microsoft-signed WebView2 prerequisite embedded.
Signature trust/revocation can depend on local trust stores and network access;
verify the package on your approved validation host, not by disabling trust
checks. Record offline install separately if trust cannot be checked offline.

A fresh VM can exercise the smoke test with `-RequireSigned -DisposableMachine`
alone. It installs, repairs, uninstalls and checks service, loopback, shortcuts
and data retention. On a separate fresh VM, run the reboot/restore path:

```powershell
$installer = 'C:\TestArtifacts\PlantReport-Setup-1.2.3.exe'
$checkpoint = Join-Path $env:LOCALAPPDATA 'PlantReport-qualification-1.2.3'
.\scripts\test-installer.ps1 -Installer $installer -DisposableMachine -RequireSigned -RecoveryDirectory $checkpoint
```

The checkpoint is a new private local directory. Enter a strong **test-only**
password when prompted. The script takes a cold, SHA-256-checked data snapshot
and saves the installed configuration beside it. It leaves the test install
running. Reboot the VM normally. Do not start the service manually after
reboot. Reopen PowerShell elevated, set the same approved signer thumbprint
as before, and run:

```powershell
$installer = 'C:\TestArtifacts\PlantReport-Setup-1.2.3.exe'
$checkpoint = Join-Path $env:LOCALAPPDATA 'PlantReport-qualification-1.2.3'
.\scripts\test-installer.ps1 -Installer $installer -DisposableMachine -RequireSigned -RecoveryDirectory $checkpoint -AfterReboot
```

The script checks Windows reboot, automatic service readiness, test account,
machine code, version and site settings. It deliberately changes the **VM's**
test site name, cold-restores the data, then checks the original name and
account again, including an existing session that depends on the restored key
ring. It never intentionally deletes the previous test data. Retain evidence
privately and discard the VM. Do not use this script to overwrite a
customer's installation. See [Deployment](DEPLOYMENT.md) for the separate
customer backup and rollback procedure. A customer restore must additionally
verify the configured SQL source, audit history, reports and license; copied
files alone do not prove cross-machine recovery.

Also open the actual WPF desktop as a standard Windows user, not just a browser.
Test first sign-in, resuming the app after a Windows restart, and saving a PDF
and XLSX to an operator-writable directory. Verify launch after close and verify
the service remains running when the desktop closes.

## 3. Run a one-machine acceptance test

- Agree on machine/table, allowed columns, source clock and timezone,
  collection key, retention and export window with the site. Get the site's
  expected volumes and latency. Use a SQL identity with `SELECT` only on
  explicitly approved reporting tables/views, not database-wide reader
  access. Verify authentication and unrelated tables are not readable.
- Exercise collection in a separate fixture that resembles the site's
  machine data. Use distinct stable row IDs, repeated timestamps, identical
  readings with distinct IDs, a burst larger than one page, and a short
  connection outage. Inject and disconnect only in the lab. At the customer
  site, observe normal read-only collection unless a controlled test is
  explicitly authorized. Compare expected source row IDs/counts with archive
  IDs/counts across the initial baseline, outage and restart. Pass only if
  the checked range reconciles; show stale status while disconnected. A
  rolling-window source without a reliable increasing key is not
  guaranteed lossless and must be labeled as such.
- In the same operator workflow, read one numeric trend, choose the source
  and period, and preview/export the same columns to PDF and XLSX. Compare
  boundary times and sampled values against the approved SQL source. Distinguish
  **machine time** from time the service archived the record. Verify headings,
  units and time zone with the site rather than guessing machine tags.
- Keep the customer pilot scope to the agreed site, machine and export formats.
  Record unknowns, exception handling, installer hash, signer, rollback,
  agreed support contact, and who approved the test. Collect a pass/fail for
  every item before an expanded rollout. Do not claim regulatory qualification
  from this engineering checklist.
