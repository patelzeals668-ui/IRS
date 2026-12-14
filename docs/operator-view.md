# Operator view: one source for live readings and archive reports

1. An administrator sets up an approved, read-only SQL source and starts collection once.
2. In **Dashboard**, select that source. Choose the display/export columns once;
   the app remembers them for your account and source on this device.
3. Numeric measurements use their real column names. Event sources show counts
   for the loaded records, not a sensor trend or a total from the entire archive.
4. In **Report for this machine**, choose a range and click **Preview**, **PDF**
   or **Excel**. Preview shows at most 50 matching rows; exports use the same
   source, range and columns, without the preview limit. PDF supports up to 12
   selected source columns, Excel up to 64.
5. The range filters **when PlantReport archived each row**. The machine's own
   timestamp is shown as stored when selected. The end of the range is exclusive.

Reports and Data Explorer remain available for existing template reports and
connection setup. No changes to SQL permissions, polling behavior or PDF branding.
