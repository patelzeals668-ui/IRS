# Machine-clock and archived-time reports

Dashboard reports default to **Machine time**. Enter the displayed machine-clock
time using the configured SQL timestamp column. The interval is start inclusive,
end exclusive. Timezone offsets in SQL values remain in the report as stored.
Filtering compares the displayed wall time; it does not convert between time
zones or infer one. If a daylight-saving hour repeats, both matching archived
rows are included. Use **Archived time** to select a specific sequence of
observations by the collector's clock (inputs follow your browser's local
clock; exports identify the archive time in UTC).

Preview, PDF and Excel use the same source, columns and range. Machine time and
archived UTC are both provided for new reports. Rows with missing or malformed
source timestamps are excluded from Machine time, and the number in the archive
is reported. The Archived time filter can still include such rows.

Older archives are indexed without altering payloads. The first Machine time
request indexes up to 10,000 legacy rows and returns no partial result if more
remain. Retry Preview to continue from the last indexed row, or use Archived
time while legacy indexing is in progress. New entries are indexed when saved.
This filters rows already collected by PlantReport, not records that were never
collected or were missed in window mode.
