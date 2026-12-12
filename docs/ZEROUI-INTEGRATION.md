# ZeroUI presentation integration

Upstream: https://github.com/kzxl/ZeroPlatform/tree/1458df20f21824869f9950906b70fe6cfb3be33b

This is a selective, source-vendored integration, not a full ZeroPlatform installation. MIT notices are distributed in the frontend public assets and desktop output. No new npm/NuGet dependency or remote runtime is required.

- React: upstream StatusBadge, StatusBadgeModel, theme CSS and DataGridEngine; adapted type imports to IRS TypeScript settings, explicit light theme, searchable/paged archive table (only the currently loaded archive page). No client-side numeric sorting or loss of raw archived values. The Dashboard keeps its existing source selectors, history API and polling.
- WPF: adapted upstream ZStatusBadge drawing control, using a small local light token palette instead of importing the full .NET Framework/.NET 8 graphics and industrial package graph. Native footer identifies development versus installed endpoint and reports backend readiness, not PLC or collector health. No changes to WebView2 trust, cookies, navigation or downloads.
- Existing report exports, SQL permissions, collector, archive format and installer lifecycle remain unchanged. No claim of ISA-101 or pharmaceutical compliance.
- ZeroHistorianPipeline and StoreAndForwardWorker were reviewed as architectural references; neither has been wired in. A subsequent independently tested multi-source collector migration must preserve existing row payloads, cursor atomicity, timestamps and history. Do not convert SQL rows into lossy numeric-only telemetry.

## Verification

Run frontend lint/build and the solution build/tests; test browser and native Debug desktop using the same backend. Check connecting/ready/unavailable status, archive search and paging, unchanged PDF/XLSX output, and installed package on a disposable Windows test machine. Native display and customer SQL validation require Windows execution; CI build is not equivalent to a UI smoke test.
