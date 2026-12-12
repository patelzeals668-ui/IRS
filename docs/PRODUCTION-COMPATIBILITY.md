# Production engineering and Windows compatibility

## Product scope

PlantReport starts at the SQL Server already populated by the plant's existing PLC/HMI/SCADA/data collector. It is not a PLC programmer or replacement for those systems. It uses authorized read-only SQL access; machine and engineering-unit mappings require site confirmation. Auto-classification is a suggestion, not validated process semantics.

## Windows release targets

Microsoft documents .NET 10 x86/x64 and Windows 10 LTSC/Enterprise builds 1607/1809/21H2 while the operating system is in support. WebView2 lists Windows 10 LTSC variants. Runtime support alone is not application qualification.

- https://learn.microsoft.com/dotnet/core/install/windows
- https://learn.microsoft.com/microsoft-edge/webview2/
- https://developer.microsoft.com/microsoft-edge/webview2/

| Target | Release gate |
| --- | --- |
| Windows 11 x64 | Installer/service/native UI/PDF/XLSX smoke test |
| Windows 10 22H2 x64 and x86 | Compatibility testing; OS servicing status must be verified |
| Windows 10 LTSC 2019 (17763), 2021 (19044), x64/x86 | Primary legacy candidate matrix, clean install/upgrade, actual 32-bit OS testing |
| Windows 10 LTSC 2016 (14393) | Investigation only; current installer intentionally rejects below 17763 |
| Windows Server 2019/2022/2025 x64 with desktop experience | Installed service and desktop smoke tests |
| ARM64, Windows 7/8.1 or unsupported Windows | Not qualified or promised |

Existing x64 build remains the default and keeps the same installer name. A separate x86 candidate uses the same service, application data and UI code. It is restricted to x86 Windows, to avoid overwriting a 64-bit installation. Download the official Microsoft x86 Evergreen Standalone Installer and pass it explicitly. The Microsoft signature is checked. Do not substitute an x64 runtime.

```powershell
./scripts/build-release.ps1 -Version 1.0.0 -Architecture x64
./scripts/build-release.ps1 -Version 1.0.0 -Architecture x86 -WebView2Installer 'C:\path\MicrosoftEdgeWebView2RuntimeInstallerX86.exe'
```

The x86 candidate output is PlantReport-Setup-1.0.0-x86.exe. Build checks validate PE architecture of apphosts, WebView2 loader, SQLite and PDF native renderer; they do not prove native library loading. CI publishes x86 on a 64-bit runner, not on a genuine 32-bit OS. No customer Windows PC or old Windows runtime evidence is available. Never market a build as compatible with all Windows versions.

## Required industrial acceptance

1. Disposable Windows images: minimum OS build, x86/x64, offline installation, machine-wide runtime, service identity, setup/repair/uninstall and backup restoration. Test the actual WPF/WebView2 window, PDF and XLSX, not just browser and /api/health.
2. Synthetic SQL Server: at least two independent sources, 1-second committed inserts, different schemas, slow/disconnected source, duplicate timestamps, late commits, backfill, restart and long-run reconciliation of source/archive rows. Do not use real production machines for fault injection.
3. Operators: local SQL discovery/approved access, saved connection, select machine/table, monitor live, view events separately, retrieve archive and export while SQL source is offline.
4. Resource budgets on representative low-end PCs: measure CPU, RAM, disk, SQL query cost, end-to-end delay; ensure query plans use approved indexes. Test 72h collection and disk exhaustion, recovery and backup.
5. Secure configuration: least-privilege SQL login, audited setup/recovery, supported OS and runtime updates, code signing, dependency review, controlled access and retention. GMP/Part 11 qualification is a separate site process.

## Remaining product work

- Reliable schema classification and saved machine/tag/engineering-unit mapping, long-format tag tables and vendor-specific adapters beyond Beijer.
- Fully guided first setup including actual service-access verification and automatic saved connection.
- Configurable historical date range in source timezone, persistent named dashboards, event summaries and charts/print reports.
- Reconciliation for out-of-order commits, reseed, mutable rows, CDC/Change Tracking with authorized DBA approval; current identity/window readers are not lossless guarantees.
- Persistent backup scheduling, storage health, restore workflow, and real integration/load/OS tests. No customer release until qualified.
