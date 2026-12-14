# Operator workspace refinement

This change consolidates existing operations rather than adding another subsystem. Data Explorer owns SQL connection/database/table selection, preview text filters, column selection, export and starting existing service collection. Dashboard consumes configured profiles and links back to the selected source. One supported time column is selected automatically; a saved time column is reused when possible. Multiple plausible timestamps require an explicit commissioning decision. No source time column or source timestamps are deleted.

Dashboard separates live values, history and archive export instead of rendering all three together. The older viewer-scoped LiveMonitor API remains available for compatibility but its duplicate UI is removed. SQL preview filtering is text contains, not a new general SQL query builder. Collection is full-source and does not inherit preview filters; export/preview use the same selected columns and text filter. Existing Reports layouts retain their independent report filters and can open with the Explorer source preselected.

Native WPF shell and SQL setup use shared local light design tokens and consistent button styles. The application remains WPF hosting WebView2; no second native monitoring UI, external chart package or gateway is added. ZeroPlatform's ZeroWpfTheme was reviewed as a design reference; existing MIT-vendored controls remain in use. Other external repositories are not required for this UI cleanup.

Verify on Windows: fresh build, login, default connection, source selection, ambiguous timestamp, start/open/pause monitoring, navigation to report layouts, filtered preview/export, read-only and permission errors, existing archives, native dialog keyboard/focus and 1024x768 layout. CI build is not proof of native visual verification.

## Customize PDF

An administrator can open **Reports → Customize PDF** in either the browser or the Windows desktop app. The drawer saves one layout for the site. Future PDFs from Reports, Data Explorer, and saved Dashboard history use it; Excel and existing exports are unchanged.

Choose a PNG logo (up to 160 KB, 1200 × 600), its position, the company title, and optional header and footer text. Choose whether to show the report title, print date, authenticated printer name and role, report type, and page numbers. Print details can move to the footer. Trial markings remain mandatory, and users cannot enter a different printer identity. Save and export a PDF to check the result before using it on site.
