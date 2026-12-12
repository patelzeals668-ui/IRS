// Adapted from ZeroUI.React DataGridLite and DataGridModel (MIT).
// Search and pagination are intentionally scoped to the loaded archive page.
import { useMemo, useState } from 'react'
import { Button, Group, Text, TextInput } from '@mantine/core'
import { DataGridEngine } from './core/models/DataGridModel'
import type { ColumnDef } from './core/models/DataGridModel'

type Row = { id: number; observed: string; values: string[] }
type GridRow = Record<string, unknown> & { id: number }
const pageSize = 30

export function ArchiveGrid({ rows, columns }: { rows: Row[]; columns: string[] }) {
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const definitions = useMemo<ColumnDef<GridRow>[]>(() => [
    { key: 'observed', title: 'Archived locally' },
    ...columns.map((title, i) => ({ key: 'field' + i, title })),
  ], [columns])
  const data = useMemo<GridRow[]>(() => rows.map(row => ({ id: row.id, observed: row.observed,
    ...Object.fromEntries(row.values.map((v, i) => ['field' + i, v])) })), [rows])
  const filtered = useMemo(() => DataGridEngine.filterRows(data, search, definitions), [data, search, definitions])
  const pages = Math.max(1, Math.ceil(filtered.length / pageSize))
  const current = Math.min(page, pages)
  const visible = DataGridEngine.paginateRows(filtered, current, pageSize)
  return <section className="zero-archive-grid" aria-label="Archived readings grid">
    <Group justify="space-between" align="end">
      <TextInput label="Search loaded archive page" placeholder="Search readings…" value={search} onChange={e => { setSearch(e.currentTarget.value); setPage(1) }} />
      <Text size="sm" c="dimmed">{filtered.length} matching / {rows.length} loaded records</Text>
    </Group>
    <div className="archive-table"><table><thead><tr>{definitions.map(col => <th key={col.key} scope="col">{col.title}</th>)}</tr></thead>
      <tbody>{visible.map(row => <tr key={row.id}>{definitions.map(col => <td key={col.key}>{String(row[col.key] ?? '—')}</td>)}</tr>)}</tbody></table>
      {!visible.length && <Text p="sm" c="dimmed">No matching records on this archive page.</Text>}
    </div>
    <Group justify="space-between" mt="xs">
      <Text size="sm">Grid page {current} of {pages}</Text>
      <Group gap="xs"><Button variant="default" disabled={current<=1} onClick={()=>setPage(current-1)}>Previous</Button><Button variant="default" disabled={current>=pages} onClick={()=>setPage(current+1)}>Next</Button></Group>
    </Group>
  </section>
}
