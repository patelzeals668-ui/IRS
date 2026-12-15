import {
  Alert,
  Button,
  Card,
  Group,
  Pagination,
  ScrollArea,
  Select,
  SimpleGrid,
  Stack,
  Switch,
  Table,
  Text,
  TextInput,
  Title,
} from '@mantine/core'
import { IconFileSpreadsheet, IconFileTypePdf, IconPlayerPlay } from '@tabler/icons-react'
import { useEffect, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { api, download, formatCell, type DatabaseInfo, type ExplorerConnection, type ReportKind, type ReportRequest, type ReportResult } from '../api'
import { notifyError, notifyOk } from '../notify'
import { useSession } from '../session'
import PdfLayoutDrawer from './PdfLayoutDrawer'

interface ReportOption {
  kind: ReportKind
  table: string
  label: string
  timeColumns: string[]
  defaultTimeColumn: string | null
  userColumn: string | null
  canSearchText: boolean
  hasPrimaryKey: boolean
}

const PAGE_SIZE = 100
const localDateParam = (value: string | null) => value && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2})?$/.test(value) ? value : ''
const optionKey = (option: ReportOption) => `${option.kind}:${option.table}`

export default function ReportsPage() {
  const { license, user: signedInUser } = useSession()
  const [params]=useSearchParams()
  const [initialTable,setInitialTable]=useState(()=>params.get('table'))
  const [sources, setSources] = useState<ExplorerConnection[] | null>(null)
  const [connectionId, setConnectionId] = useState<string | null>(()=>params.get('connection'))
  const [options, setOptions] = useState<ReportOption[] | null>(null)
  const [schemaError, setSchemaError] = useState<string | null>(null)
  const [retry, setRetry] = useState(0)
  const [databases, setDatabases] = useState<DatabaseInfo[] | null>(null)
  const [dbError, setDbError] = useState<string | null>(null)
  const [showAll, setShowAll] = useState(false)
  const [database, setDatabase] = useState<string | null>(()=>params.get('database'))
  const [table, setTable] = useState<string | null>(null)
  const [initialTimeColumn, setInitialTimeColumn] = useState(() => params.get('timeColumn'))
  const [timeColumn, setTimeColumn] = useState<string | null>(null)
  const [from, setFrom] = useState(() => localDateParam(params.get('from')))
  const [to, setTo] = useState(() => localDateParam(params.get('to')))
  const [user, setUser] = useState('')
  const [search, setSearch] = useState('')
  const [ascending, setAscending] = useState(false)
  const [result, setResult] = useState<ReportResult | null>(null)
  const [busy, setBusy] = useState<string | null>(null)

  useEffect(() => {
    let active = true
    api.get<ExplorerConnection[]>('/api/explorer/connections').then((items) => {
      if (!active) return
      setSources(items)
      setConnectionId((id) => items.some((source) => source.id === id) ? id : items[0]?.id ?? null)
    }).catch((e: Error) => { if (active) setDbError(e.message) })
    return () => { active = false }
  }, [retry])

  useEffect(() => {
    if (!connectionId) return
    let active = true
    api.get<DatabaseInfo[]>(`/api/databases?connectionId=${encodeURIComponent(connectionId)}`).then((dbs) => {
      if (!active) return
      setDatabases(dbs)
      setDatabase((db) => dbs.some((item) => item.name === db) ? db : dbs.find((item) => item.looksLikeBdc)?.name ?? dbs[0]?.name ?? null)
    }).catch((e: Error) => { if (active) setDbError(e.message) })
    return () => { active = false }
  }, [connectionId, retry])

  useEffect(() => {
    if (!connectionId || !database) return
    let active = true
    const params = new URLSearchParams({ connectionId, database })
    api.get<ReportOption[]>(`/api/reports/options?${params}`).then((items) => {
      if (!active) return
      setOptions(items)
      const match = items.find(item => item.table === initialTable || item.table === 'dbo.' + initialTable)
      const next = match ?? (initialTable ? undefined : items[0])
      setTable(next ? optionKey(next) : null)
      setTimeColumn(initialTimeColumn && next?.timeColumns.includes(initialTimeColumn) ? initialTimeColumn : next?.defaultTimeColumn ?? null)
    }).catch((e: Error) => { if (active) setSchemaError(e.message) })
    return () => { active = false }
  }, [connectionId, database, retry, initialTable, initialTimeColumn])

  const selected = options?.find((option) => optionKey(option) === table)
  const dbOptions = (databases ?? []).filter((d) => showAll || d.looksLikeBdc || d.name === database).map((d) => d.name)
  const invalidRange = Boolean(timeColumn && from && to && from >= to)

  const buildRequest = (page: number): ReportRequest => ({
    connectionId: connectionId!,
    database: database!,
    kind: selected!.kind,
    table: selected!.table,
    timeColumn,
    from: timeColumn && from ? from : null,
    to: timeColumn && to ? to : null,
    user: selected!.userColumn && user ? user : null,
    search: selected!.canSearchText && search ? search : null,
    ascending,
    page,
    pageSize: PAGE_SIZE,
  })

  const run = async (page = 1) => {
    if (!database || !connectionId || !selected) return
    setBusy('run')
    try {
      setResult(await api.post<ReportResult>('/api/reports/query', buildRequest(page)))
    } catch (e) {
      notifyError(e)
    } finally {
      setBusy(null)
    }
  }

  const exportAs = async (format: 'pdf' | 'xlsx') => {
    if (!database || !connectionId || !selected) return
    setBusy(format)
    try {
      const message = await download('/api/reports/export', { report: buildRequest(1), format })
      notifyOk(message)
    } catch (e) {
      notifyError(e)
    } finally {
      setBusy(null)
    }
  }

  const clearFilters = () => {
    setFrom('')
    setTo('')
    setUser('')
    setSearch('')
    setAscending(false)
    setResult(null)
  }

  return (
    <Stack>
      <Title order={2}>Reports</Title>
      {sources?.length === 0 && <Alert>Add a SQL Server connection in Data Explorer or ask an administrator to share one.</Alert>}
      {(dbError || schemaError) && (
        <Alert color="red" title="Cannot load report sources">
          <Group justify="space-between">
            <Text size="sm">{dbError || schemaError}</Text>
            <Button size="xs" onClick={() => { setDbError(null); setSchemaError(null); setRetry((value) => value + 1) }}>Retry</Button>
          </Group>
        </Alert>
      )}
      {initialTable && options && options.length>0 && !selected && <Alert>That table is not available for reporting on this connection. Choose an approved table.</Alert>}
      {database && options?.length === 0 && <Alert>No reporting tables or views are available in this database.</Alert>}
      <Card withBorder>
        <Stack>
          <SimpleGrid cols={{ base: 1, md: 3 }}>
            <Select label="SQL Server connection" value={connectionId} allowDeselect={false}
              data={(sources ?? []).map((source) => ({ value: source.id, label: source.name }))}
              placeholder={sources ? 'Select a connection' : 'Loading connections?'}
              disabled={busy !== null}
              onChange={(value) => {
                setInitialTable(null)
                setInitialTimeColumn(null)
                setConnectionId(value)
                setDatabase(null)
                setDatabases(null)
                setOptions(null)
                setTable(null)
                setTimeColumn(null)
                clearFilters()
                setDbError(null)
                setSchemaError(null)
              }}
            />
            <Select
              label="Machine database"
              data={dbOptions}
              value={database}
              onChange={(v) => {
                setInitialTable(null)
                setInitialTimeColumn(null)
                setDatabase(v)
                setOptions(null)
                setTable(null)
                setSchemaError(null)
                setTimeColumn(null)
                clearFilters()
              }}
              placeholder={databases ? 'Select a database' : 'Loading...'}
              disabled={busy !== null || !connectionId}
              searchable
              nothingFoundMessage="No databases found"
            />
            <Select label="Report table" value={table} searchable allowDeselect={false}
              data={(options ?? []).map((option) => ({ value: optionKey(option), label: `${option.table} · ${option.label}` }))}
              onChange={(value) => {
                setTable(value)
                setTimeColumn(options?.find((option) => optionKey(option) === value)?.defaultTimeColumn ?? null)
                clearFilters()
              }}
              placeholder={database && !options && !schemaError ? 'Loading tables…' : 'Find a table or view'}
              nothingFoundMessage="No matching table or view"
              disabled={busy !== null || !options?.length}
            />
          </SimpleGrid>
          {selected && (
            <SimpleGrid cols={{ base: 1, sm: 2, md: 4 }}>
              {selected.timeColumns.length > 1 && (
                <Select label="Date/time column" data={selected.timeColumns} value={timeColumn}
                  allowDeselect={false} disabled={busy !== null}
                  onChange={(value) => { setTimeColumn(value); setResult(null) }} />
              )}
              {timeColumn && <>
                <TextInput type="datetime-local" label="From" description={timeColumn} value={from} disabled={busy !== null} onChange={(e) => { setFrom(e.currentTarget.value); setResult(null) }} />
                <TextInput type="datetime-local" label="To" description="End time excluded" value={to} disabled={busy !== null} onChange={(e) => { setTo(e.currentTarget.value); setResult(null) }} />
              </>}
              {selected.userColumn && <TextInput label="User" placeholder="Any" value={user} disabled={busy !== null} onChange={(e) => { setUser(e.currentTarget.value); setResult(null) }} />}
              {selected.canSearchText && <TextInput label="Contains text" placeholder="Any" value={search} disabled={busy !== null} onChange={(e) => { setSearch(e.currentTarget.value); setResult(null) }} />}
            </SimpleGrid>
          )}
          {invalidRange && <Alert color="orange">From must be earlier than To.</Alert>}
          {selected && !timeColumn && <Text size="sm" c="dimmed">This table has no SQL date/time column; reports are not filtered by date.</Text>}
          {selected && !selected.hasPrimaryKey && <Text size="sm" c="dimmed">This source has no primary key. Page order can change between reads.</Text>}
          <Group justify="space-between">
            <Group>
              {timeColumn && <Switch label="Oldest first" checked={ascending} disabled={busy !== null} onChange={(e) => { setAscending(e.currentTarget.checked); setResult(null) }} />}
              <Switch label="Show all databases" checked={showAll} onChange={(e) => setShowAll(e.currentTarget.checked)} />
            </Group>
            <Group>
              {signedInUser?.role === 'Admin' && <PdfLayoutDrawer readOnly={Boolean(license?.readOnly)} />}
              <Button leftSection={<IconPlayerPlay size={16} />} onClick={() => run(1)} loading={busy === 'run'} disabled={!selected || invalidRange || busy !== null}>
                Run report
              </Button>
              <Button
                variant="light"
                color="red"
                leftSection={<IconFileTypePdf size={16} />}
                onClick={() => exportAs('pdf')}
                loading={busy === 'pdf'}
                disabled={!selected || invalidRange || busy !== null || license?.readOnly}
              >
                PDF
              </Button>
              <Button
                variant="light"
                color="green"
                leftSection={<IconFileSpreadsheet size={16} />}
                onClick={() => exportAs('xlsx')}
                loading={busy === 'xlsx'}
                disabled={!selected || invalidRange || busy !== null || license?.readOnly}
              >
                Excel
              </Button>
            </Group>
          </Group>
        </Stack>
      </Card>

      {result && (
        <Card withBorder>
          <Stack>
            <Group justify="space-between">
              <div>
                <Title order={3}>{result.title}</Title>
                <Text size="sm" c="dimmed">
                  {result.database} / {result.table} : {result.total.toLocaleString()} record(s)
                </Text>
              </div>
              {result.total > result.pageSize && (
                <Pagination total={Math.ceil(result.total / result.pageSize)} value={result.page} onChange={run} size="sm" />
              )}
            </Group>
            {result.summary && result.summary.rows.length > 0 && (
              <div>
                <Text fw={600} size="sm" mb={4}>
                  {result.summary.title}
                </Text>
                <Table withTableBorder striped w="auto" fz="sm">
                  <Table.Thead>
                    <Table.Tr>
                      {result.summary.columns.map((c) => (
                        <Table.Th key={c}>{c}</Table.Th>
                      ))}
                    </Table.Tr>
                  </Table.Thead>
                  <Table.Tbody>
                    {result.summary.rows.map((r, i) => (
                      <Table.Tr key={i}>
                        {r.map((v, j) => (
                          <Table.Td key={j}>{v}</Table.Td>
                        ))}
                      </Table.Tr>
                    ))}
                  </Table.Tbody>
                </Table>
              </div>
            )}
            <ScrollArea>
              <Table striped highlightOnHover withTableBorder stickyHeader fz="sm" className="report-table" data-testid="report-table">
                <Table.Thead>
                  <Table.Tr>
                    {result.columns.map((c) => (
                      <Table.Th key={c.name}>{c.title}</Table.Th>
                    ))}
                  </Table.Tr>
                </Table.Thead>
                <Table.Tbody>
                  {result.rows.map((r, i) => (
                    <Table.Tr key={i}>
                      {r.map((v, j) => (
                        <Table.Td key={j}>{formatCell(v, result.columns[j].type)}</Table.Td>
                      ))}
                    </Table.Tr>
                  ))}
                  {result.rows.length === 0 && (
                    <Table.Tr>
                      <Table.Td colSpan={result.columns.length}>
                        <Text c="dimmed" ta="center">
                          No records match the filters.
                        </Text>
                      </Table.Td>
                    </Table.Tr>
                  )}
                </Table.Tbody>
              </Table>
            </ScrollArea>
          </Stack>
        </Card>
      )}
    </Stack>
  )
}
