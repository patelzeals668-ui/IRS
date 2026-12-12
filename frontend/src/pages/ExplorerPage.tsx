import LiveMonitor from './explorer/LiveMonitor'
import AccessGuide from './explorer/AccessGuide'
import {
  ActionIcon,
  Alert,
  Anchor,
  Badge,
  Breadcrumbs,
  Button,
  Card,
  Checkbox,
  Group,
  Menu,
  Modal,
  ScrollArea,
  Select,
  SimpleGrid,
  Skeleton,
  Stack,
  Stepper,
  Table,
  Text,
  TextInput,
  Title,
  Tooltip,
} from '@mantine/core'
import {
  IconAlertTriangle,
  IconColumns,
  IconDatabase,
  IconDots,
  IconEye,
  IconFileSpreadsheet,
  IconFileTypePdf,
  IconKey,
  IconPlugConnected,
  IconPlus,
  IconRefresh,
  IconSearch,
  IconServer,
  IconShieldCheck,
  IconTable,
  IconTrash,
} from '@tabler/icons-react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useDeferredValue, useMemo, useState } from 'react'
import {
  api,
  download,
  formatCell,
  type ExplorerColumn,
  type ExplorerConnectResult,
  type ExplorerConnection,
  type ExplorerDatabase,
  type ExplorerTable,
  type PreviewResult,
  type ServerInfo,
} from '../api'
import { notifyError, notifyOk } from '../notify'
import { useSession } from '../session'
import ConnectionForm from './explorer/ConnectionForm'
import PickList from './explorer/PickList'

const base = '/api/explorer/connections'
const keys = {
  connections: ['explorer', 'connections'] as const,
  databases: (id: string) => ['explorer', id, 'databases'] as const,
  tables: (id: string, db: string) => ['explorer', id, 'tables', db] as const,
  columns: (id: string, db: string, schema: string, table: string) => ['explorer', id, 'columns', db, schema, table] as const,
}

type TableRef = { schema: string; name: string }
const tableKey = (t: TableRef) => `${t.schema}.${t.name}`

export default function ExplorerPage() {
  const { user, license } = useSession()
  const qc = useQueryClient()
  const [connectionId, setConnectionId] = useState<string | null>(null)
  const [serverInfo, setServerInfo] = useState<Record<string, ServerInfo>>({})
  const [database, setDatabase] = useState<string | null>(null)
  const [table, setTable] = useState<TableRef | null>(null)
  const [selected, setSelected] = useState<string[]>([])
  const [filterColumn, setFilterColumn] = useState<string | null>(null)
  const [filterText, setFilterText] = useState('')
  const [preview, setPreview] = useState<PreviewResult | null>(null)
  const [formOpen, setFormOpen] = useState(false)
  const [busyExport, setBusyExport] = useState<string | null>(null)

  const [editing, setEditing] = useState<ExplorerConnection | null>(null)
  const saveDefault = useMutation({
    mutationFn: (id: string) => api.put(`${base}/${id}/default`, {}),
    onSuccess: () => { qc.invalidateQueries({ queryKey: keys.connections }); notifyOk('Default connection saved.') },
    onError: notifyError,
  })
  const connections = useQuery({ queryKey: keys.connections, queryFn: () => api.get<ExplorerConnection[]>(base) })
  const connection = connections.data?.find((c) => c.id === connectionId) ?? null

  const databases = useQuery({
    queryKey: keys.databases(connectionId ?? ''),
    queryFn: () => api.get<ExplorerDatabase[]>(`${base}/${connectionId}/databases`),
    enabled: !!connectionId,
  })
  const tables = useQuery({
    queryKey: keys.tables(connectionId ?? '', database ?? ''),
    queryFn: () => api.get<ExplorerTable[]>(`${base}/${connectionId}/tables?database=${encodeURIComponent(database!)}`),
    enabled: !!connectionId && !!database,
  })
  const columns = useQuery({
    queryKey: keys.columns(connectionId ?? '', database ?? '', table?.schema ?? '', table?.name ?? ''),
    queryFn: () =>
      api.get<ExplorerColumn[]>(
        `${base}/${connectionId}/columns?database=${encodeURIComponent(database!)}&schema=${encodeURIComponent(table!.schema)}&table=${encodeURIComponent(table!.name)}`,
      ),
    enabled: !!connectionId && !!database && !!table,
  })

  const selection = () => ({
    database: database!,
    schema: table!.schema,
    table: table!.name,
    filter: filterColumn && filterText.trim() ? { column: filterColumn, contains: filterText } : null,
    // keep catalog order regardless of click order
    columns: (columns.data ?? []).filter((c) => selected.includes(c.name)).map((c) => c.name),
  })

  const runPreview = useMutation({
    mutationFn: () => api.post<PreviewResult>(`${base}/${connectionId}/preview`, selection()),
    onSuccess: setPreview,
  })

  const test = useMutation({
    mutationFn: (id: string) => api.post<ExplorerConnectResult>(`${base}/${id}/test`),
    onSuccess: (r) => {
      setServerInfo((s) => ({ ...s, [r.connection.id]: r.server }))
      notifyOk(`Connected to ${r.connection.name}`)
    },
    onError: notifyError,
  })

  const remove = useMutation({
    mutationFn: (id: string) => api.del(`${base}/${id}`),
    onSuccess: (_, id) => {
      qc.removeQueries({ queryKey: ['explorer', id] })
      qc.invalidateQueries({ queryKey: keys.connections })
      if (id === connectionId) chooseConnection(null)
    },
    onError: notifyError,
  })

  function chooseConnection(id: string | null) {
    setConnectionId(id)
    setDatabase(null)
    setTable(null)
    setSelected([])
    setFilterColumn(null)
    setFilterText('')
    setPreview(null)
    runPreview.reset()
  }
  function chooseDatabase(db: string) {
    if (db === database) return
    setDatabase(db)
    setTable(null)
    setSelected([])
    setFilterColumn(null)
    setFilterText('')
    setPreview(null)
    runPreview.reset()
  }
  function chooseTable(t: TableRef) {
    if (table && tableKey(t) === tableKey(table)) return
    setTable(t)
    setSelected([])
    setFilterColumn(null)
    setFilterText('')
    setPreview(null)
    runPreview.reset()
  }

  const onConnected = (r: ExplorerConnectResult) => {
    setFormOpen(false)
    setServerInfo((s) => ({ ...s, [r.connection.id]: r.server }))
    qc.setQueryData<ExplorerConnection[]>(keys.connections, (old) => [r.connection, ...(old ?? []).filter((c) => c.id !== r.connection.id)])
    chooseConnection(r.connection.id)
    if (r.connection.database) setDatabase(r.connection.database)
    notifyOk(`Connected to ${r.connection.host} as ${r.server.loginName}`)
  }

  const refreshSchema = () => {
    if (!connectionId) return
    qc.invalidateQueries({ queryKey: ['explorer', connectionId] })
  }

  const exportAs = async (format: 'pdf' | 'xlsx') => {
    setBusyExport(format)
    try {
      const message = await download(`${base}/${connectionId}/export`, { ...selection(), format })
      notifyOk(message)
    } catch (e) {
      notifyError(e)
    } finally {
      setBusyExport(null)
    }
  }

  const step = !connection ? 0 : !database ? 1 : !table ? 2 : selected.length === 0 ? 3 : !preview ? 4 : 5
  const info = connectionId ? serverInfo[connectionId] : undefined
  const times = (columns.data ?? []).filter(c => ['datetime','datetime2','datetimeoffset','smalldatetime'].includes(c.dataType)).map(c => c.name)
  const readings = (columns.data ?? []).filter(c => c.kind === 'number' && selected.includes(c.name)).map(c => c.name)
  const liveSelection = JSON.stringify({ database, schema: table?.schema, table: table?.name, values: readings })
  const restricted = databases.data?.filter(d => !d.isSystem && !d.accessible && d.state === 'ONLINE').map(d => d.name) ?? []
  const noConnections = connections.data?.length === 0

  return (
    <Stack>
      <Group justify="space-between" align="flex-end">
        <div>
          <Title order={2}>Data Explorer</Title>
          <Text c="dimmed" size="sm">
            Browse any SQL Server you can reach, pick columns and preview or export the data. Read-only: no SQL to write, nothing is ever changed.
          </Text>
        </div>
        <Button leftSection={<IconPlus size={16} />} onClick={() => setFormOpen(true)} data-testid="new-connection">
          New connection
        </Button>
      </Group>

      <Card withBorder padding="md">
        <Stepper active={step} size="sm" allowNextStepsSelect={false}>
          <Stepper.Step label="Connect" description={connection ? connection.name : 'Server credentials'} icon={<IconServer size={18} />} />
          <Stepper.Step label="Database" description={database ?? 'Pick a database'} icon={<IconDatabase size={18} />} />
          <Stepper.Step label="Table" description={table ? tableKey(table) : 'Pick a table'} icon={<IconTable size={18} />} />
          <Stepper.Step
            label="Columns"
            description={selected.length ? `${selected.length} selected` : 'Tick the columns'}
            icon={<IconColumns size={18} />}
          />
          <Stepper.Step label="Preview" description="Top 100 rows" icon={<IconEye size={18} />} />
        </Stepper>
      </Card>

      {editing && (
        <Card withBorder>
          <ConnectionForm key={editing.id} existing={editing} isAdmin={user.role === 'Admin'}
            onCancel={() => setEditing(null)} onConnected={(result) => { onConnected(result); setEditing(null) }} />
        </Card>
      )}
      {connections.isLoading ? (
        <Skeleton h={60} />
      ) : connections.error ? (
        <Alert color="red">{connections.error.message}</Alert>
      ) : noConnections ? (
        <Card withBorder padding="lg">
          <Stack gap="xs" mb="md">
            <Group gap="xs">
              <IconPlugConnected size={20} />
              <Title order={4}>Connect to a SQL Server</Title>
            </Group>
            <Text size="sm" c="dimmed">
              Enter the server details. Use a login with SELECT on approved tables or views.
            </Text>
          </Stack>
          <ConnectionForm isAdmin={user.role === 'Admin'} onConnected={onConnected} />
        </Card>
      ) : (
        <Card withBorder padding="sm">
          <Group justify="space-between" wrap="nowrap" align="flex-start">
            <Stack gap={6} style={{ flex: 1, minWidth: 0 }}>
              <Text size="xs" c="dimmed" fw={600} tt="uppercase">
                Saved connections
              </Text>
              <Group gap="xs" data-testid="connection-list">
                {connections.data!.map((c) => (
                  <Group key={c.id} gap={0} wrap="nowrap">
                    <Button
                      size="xs"
                      variant={c.id === connectionId ? 'filled' : 'light'}
                      leftSection={<IconServer size={14} />}
                      onClick={() => chooseConnection(c.id)}
                      style={{ borderTopRightRadius: 0, borderBottomRightRadius: 0 }}
                      title={`${c.host}${c.port ? ',' + c.port : ''} • ${c.authMode === 'Sql' ? c.userName : 'Windows authentication'}`}
                    >
                      {c.name}
                    </Button>
                    <Menu position="bottom-end" withinPortal>
                      <Menu.Target>
                        <ActionIcon
                          size={30}
                          variant={c.id === connectionId ? 'filled' : 'light'}
                          style={{ borderTopLeftRadius: 0, borderBottomLeftRadius: 0 }}
                          aria-label={`Options for ${c.name}`}
                        >
                          <IconDots size={14} />
                        </ActionIcon>
                      </Menu.Target>
                      <Menu.Dropdown>
                        <Menu.Label>
                          {c.host}
                          {c.port ? `,${c.port}` : ''} • {c.authMode === 'Sql' ? c.userName : 'Windows auth'}
                        </Menu.Label>
                        <Menu.Item leftSection={<IconPlugConnected size={14} />} onClick={() => test.mutate(c.id)}>
                          Test connection
                        </Menu.Item>
                        <Menu.Item onClick={() => saveDefault.mutate(c.id)}>Use as default</Menu.Item>
                        {c.owned && <Menu.Item onClick={() => setEditing(c)}>Edit</Menu.Item>}
                        {c.owned && <Menu.Item
                          color="red"
                          leftSection={<IconTrash size={14} />}
                          onClick={() => window.confirm(`Remove the saved connection "${c.name}"?`) && remove.mutate(c.id)}
                        >
                          Remove
                        </Menu.Item>}
                      </Menu.Dropdown>
                    </Menu>
                  </Group>
                ))}
              </Group>
            </Stack>
            {connection && (
              <Tooltip label="Reload databases, tables and columns from the server">
                <ActionIcon variant="default" size="lg" onClick={refreshSchema} aria-label="Refresh schema" loading={databases.isFetching}>
                  <IconRefresh size={16} />
                </ActionIcon>
              </Tooltip>
            )}
          </Group>
        </Card>
      )}

      {info && info.writePermissions.length > 0 && (
        <Alert color="yellow" icon={<IconAlertTriangle size={18} />} title="This login can modify data">
          {info.loginName} has write rights ({info.writePermissions.join(', ')}). PlantReport only ever reads, but a login limited to SELECT on approved objects is
          recommended.
        </Alert>
      )}

      {connection && (
        <>
          <Group justify="space-between">
            <Breadcrumbs separator="›" data-testid="explorer-breadcrumbs">
              <Anchor size="sm" onClick={() => chooseConnection(connection.id)}>
                <Group gap={4} wrap="nowrap">
                  <IconServer size={14} />
                  {connection.host}
                  {connection.port ? `,${connection.port}` : ''}
                </Group>
              </Anchor>
              {database && (
                <Anchor size="sm" onClick={() => { setTable(null); setSelected([]); setPreview(null) }}>
                  <Group gap={4} wrap="nowrap">
                    <IconDatabase size={14} />
                    {database}
                  </Group>
                </Anchor>
              )}
              {table && (
                <Text size="sm">
                  <Group gap={4} wrap="nowrap" component="span">
                    <IconTable size={14} />
                    {tableKey(table)}
                  </Group>
                </Text>
              )}
            </Breadcrumbs>
            {info && (
              <Group gap="xs">
                <Badge variant="light" leftSection={<IconShieldCheck size={12} />} color={info.writePermissions.length ? 'yellow' : 'green'}>
                  {info.writePermissions.length ? 'Read/write login' : 'No broad write rights detected'}
                </Badge>
                <Text size="xs" c="dimmed">
                  SQL Server {info.serverVersion} {info.edition}
                </Text>
              </Group>
            )}
          </Group>

          {restricted.length > 0 && <AccessGuide key={connection.id} databases={restricted} login={info?.loginName}
            admin={user.role === 'Admin'} busy={test.isPending}
            retry={() => test.mutate(connection.id, { onSuccess: refreshSchema })} />}
          <SimpleGrid cols={{ base: 1, md: 3 }}>
            <PickList
              testId="database-list"
              title="Databases"
              icon={<IconDatabase size={18} />}
              placeholder="Filter databases"
              empty="Select a connection"
              loading={databases.isLoading}
              error={databases.error?.message}
              selected={database}
              onSelect={chooseDatabase}
              items={databases.data?.map((d) => ({
                key: d.name,
                label: d.name,
                disabled: !d.accessible,
                description: !d.accessible ? (d.state === 'ONLINE' ? 'Access denied · check user mapping' : d.state.toLowerCase()) : undefined,
                badge: d.isSystem ? (
                  <Badge size="xs" variant="outline" color="gray">
                    system
                  </Badge>
                ) : undefined,
              }))}
            />
            <PickList
              testId="table-list"
              title="Tables"
              icon={<IconTable size={18} />}
              placeholder="Filter tables"
              empty={database ? '' : 'Select a database'}
              loading={tables.isLoading}
              error={tables.error?.message}
              selected={table ? tableKey(table) : null}
              onSelect={(k) => {
                const t = tables.data?.find((x) => tableKey(x) === k)
                if (t) chooseTable(t)
              }}
              items={tables.data?.map((t) => ({
                key: tableKey(t),
                label: t.schema === 'dbo' ? t.name : tableKey(t),
                description: `${t.columnCount} columns${t.type === 'VIEW' ? ' • view' : ''}`,
                badge:
                  t.rowCount != null ? (
                    <Badge size="xs" variant="light" color="gray">
                      {compact(t.rowCount)} rows
                    </Badge>
                  ) : undefined,
              }))}
            />
            <ColumnPicker
              columns={columns.data}
              loading={columns.isLoading}
              error={columns.error?.message}
              hasTable={!!table}
              selected={selected}
              onChange={(cols) => {
                setSelected(cols)
                setPreview(null)
              }}
            />
          </SimpleGrid>

          {table && !license?.readOnly && (times.length && readings.length && readings.length <= 24 ?
            <LiveMonitor key={connection.id + liveSelection} url={base + '/' + connection.id + '/live'}
              selection={liveSelection} times={times} render={snapshot => <PreviewTable preview={snapshot} />} /> :
            <Text size="sm" c="dimmed">Live monitoring needs a date/time column and 1–24 selected numeric columns.</Text>)}
          {table && (
            <Group align="end">
              <Select label="Filter column" placeholder="Any record" clearable value={filterColumn}
                onChange={(value) => { setFilterColumn(value); setPreview(null) }}
                data={(columns.data ?? []).filter((column) =>
                  ['char', 'nchar', 'varchar', 'nvarchar', 'text', 'ntext'].includes(column.dataType)).map((column) => column.name)} />
              <TextInput label="Contains text" value={filterText} maxLength={500} disabled={!filterColumn}
                onChange={(event) => { setFilterText(event.currentTarget.value); setPreview(null) }} />
            </Group>
          )}
          <Card withBorder padding="sm">
            <Group justify="space-between">
              <Text size="sm" c="dimmed">
                {selected.length === 0
                  ? 'Select a table and tick the columns you need.'
                  : `${selected.length} column(s) from ${database} › ${table && tableKey(table)}`}
              </Text>
              <Group>
                <Button
                  leftSection={<IconEye size={16} />}
                  onClick={() => runPreview.mutate()}
                  loading={runPreview.isPending}
                  disabled={selected.length === 0 || !!busyExport}
                  data-testid="preview-button"
                >
                  Preview data
                </Button>
                <Button
                  variant="light"
                  color="red"
                  leftSection={<IconFileTypePdf size={16} />}
                  onClick={() => exportAs('pdf')}
                  loading={busyExport === 'pdf'}
                  disabled={selected.length === 0 || !!busyExport || runPreview.isPending || license?.readOnly}
                >
                  PDF
                </Button>
                <Button
                  variant="light"
                  color="green"
                  leftSection={<IconFileSpreadsheet size={16} />}
                  onClick={() => exportAs('xlsx')}
                  loading={busyExport === 'xlsx'}
                  disabled={selected.length === 0 || !!busyExport || runPreview.isPending || license?.readOnly}
                >
                  Excel
                </Button>
              </Group>
            </Group>
          </Card>

          {runPreview.error && <Alert color="red" title="Preview failed">{runPreview.error.message}</Alert>}
          {runPreview.isPending && !preview && <Skeleton h={240} />}
          {preview && <PreviewTable preview={preview} />}
        </>
      )}

      <Modal opened={formOpen} onClose={() => setFormOpen(false)} title="New SQL Server connection" size="lg">
        <ConnectionForm isAdmin={user.role === 'Admin'} onConnected={onConnected} onCancel={() => setFormOpen(false)} />
      </Modal>
    </Stack>
  )
}

function ColumnPicker({
  columns,
  loading,
  error,
  hasTable,
  selected,
  onChange,
}: {
  columns: ExplorerColumn[] | undefined
  loading: boolean
  error?: string
  hasTable: boolean
  selected: string[]
  onChange: (cols: string[]) => void
}) {
  const [search, setSearch] = useState('')
  const deferred = useDeferredValue(search)
  const filtered = useMemo(() => {
    const q = deferred.trim().toLowerCase()
    return (columns ?? []).filter((c) => !q || c.name.toLowerCase().includes(q) || c.displayType.toLowerCase().includes(q))
  }, [columns, deferred])
  const set = useMemo(() => new Set(selected), [selected])
  const allFiltered = filtered.length > 0 && filtered.every((c) => set.has(c.name))
  const someFiltered = filtered.some((c) => set.has(c.name))

  const toggleAll = () => {
    const names = new Set(filtered.map((c) => c.name))
    onChange(allFiltered ? selected.filter((n) => !names.has(n)) : [...new Set([...selected, ...names])])
  }
  const toggle = (name: string) => onChange(set.has(name) ? selected.filter((n) => n !== name) : [...selected, name])

  return (
    <Card withBorder padding="sm" data-testid="column-list">
      <Stack gap="xs">
        <Group justify="space-between" wrap="nowrap">
          <Group gap={6}>
            <IconColumns size={18} />
            <Text fw={600}>Columns</Text>
          </Group>
          {columns && (
            <Badge variant="light" color={selected.length ? 'blue' : 'gray'}>
              {selected.length} / {columns.length}
            </Badge>
          )}
        </Group>
        <TextInput
          size="xs"
          placeholder="Filter by name or type"
          leftSection={<IconSearch size={14} />}
          value={search}
          onChange={(e) => setSearch(e.currentTarget.value)}
          disabled={!columns}
        />
        {columns && filtered.length > 0 && (
          <Checkbox
            size="xs"
            label={search ? `Select all ${filtered.length} matching` : 'Select all'}
            checked={allFiltered}
            indeterminate={!allFiltered && someFiltered}
            onChange={toggleAll}
            data-testid="select-all-columns"
          />
        )}
        <ScrollArea h={search || !columns ? 352 : 326} type="auto" offsetScrollbars>
          {loading ? (
            <Stack gap={6}>
              {Array.from({ length: 9 }, (_, i) => (
                <Skeleton key={i} h={30} radius="sm" />
              ))}
            </Stack>
          ) : error ? (
            <Text size="sm" c="red">
              {error}
            </Text>
          ) : !columns ? (
            <Text size="sm" c="dimmed" ta="center" mt="xl">
              {hasTable ? '' : 'Select a table'}
            </Text>
          ) : (
            <Stack gap={0}>
              {filtered.map((c) => (
                <Group key={c.name} justify="space-between" wrap="nowrap" px={6} py={5} className="explorer-column" style={{ borderRadius: 4 }}>
                  <Checkbox
                    size="xs"
                    checked={set.has(c.name)}
                    onChange={() => toggle(c.name)}
                    label={
                      <Group gap={4} wrap="nowrap">
                        {c.isPrimaryKey && (
                          <Tooltip label="Primary key">
                            <IconKey size={12} color="var(--mantine-color-yellow-7)" />
                          </Tooltip>
                        )}
                        <Text size="sm" truncate maw={170}>
                          {c.name}
                        </Text>
                      </Group>
                    }
                    styles={{ body: { alignItems: 'center' }, labelWrapper: { minWidth: 0 } }}
                  />
                  <Group gap={4} wrap="nowrap">
                    {c.isNullable && (
                      <Text size="xs" c="dimmed">
                        null
                      </Text>
                    )}
                    <Badge size="xs" variant="light" color={kindColor[c.kind]} tt="none">
                      {c.displayType}
                    </Badge>
                  </Group>
                </Group>
              ))}
            </Stack>
          )}
        </ScrollArea>
      </Stack>
    </Card>
  )
}

const kindColor: Record<ExplorerColumn['kind'], string> = {
  datetime: 'violet',
  number: 'teal',
  bool: 'orange',
  binary: 'gray',
  text: 'blue',
}

function PreviewTable({ preview }: { preview: PreviewResult }) {
  return (
    <Card withBorder data-testid="preview-card">
      <Stack gap="xs">
        <Group justify="space-between">
          <div>
            <Title order={4}>
              {preview.schema}.{preview.table}
            </Title>
            <Text size="sm" c="dimmed">
              Showing {preview.rows.length.toLocaleString()} of{' '}
              {preview.totalRows != null ? `about ${preview.totalRows.toLocaleString()}` : 'unknown'} rows (top {preview.limit}) • {preview.elapsedMs} ms
            </Text>
          </div>
          <Badge variant="light" color="green" leftSection={<IconShieldCheck size={12} />}>
            Read-only query
          </Badge>
        </Group>
        <ScrollArea.Autosize mah={520} type="auto">
          <Table striped highlightOnHover withTableBorder withColumnBorders stickyHeader fz="sm" className="report-table" data-testid="preview-table">
            <Table.Thead>
              <Table.Tr>
                <Table.Th c="dimmed">#</Table.Th>
                {preview.columns.map((c) => (
                  <Table.Th key={c.name}>
                    <Text size="sm" fw={600} style={{ whiteSpace: 'nowrap' }}>
                      {c.name}
                    </Text>
                    <Text size="xs" c="dimmed" fw={400}>
                      {c.dataType}
                    </Text>
                  </Table.Th>
                ))}
              </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
              {preview.rows.map((r, i) => (
                <Table.Tr key={i}>
                  <Table.Td c="dimmed">{i + 1}</Table.Td>
                  {r.map((v, j) => (
                    <Table.Td key={j} style={{ whiteSpace: 'nowrap' }}>
                      {v === null ? (
                        <Text span size="xs" c="dimmed" fs="italic">
                          NULL
                        </Text>
                      ) : (
                        formatCell(v, preview.columns[j].kind)
                      )}
                    </Table.Td>
                  ))}
                </Table.Tr>
              ))}
              {preview.rows.length === 0 && (
                <Table.Tr>
                  <Table.Td colSpan={preview.columns.length + 1}>
                    <Text c="dimmed" ta="center">
                      The table is empty.
                    </Text>
                  </Table.Td>
                </Table.Tr>
              )}
            </Table.Tbody>
          </Table>
        </ScrollArea.Autosize>
      </Stack>
    </Card>
  )
}

function compact(n: number): string {
  return Intl.NumberFormat(undefined, { notation: 'compact', maximumFractionDigits: 1 }).format(n)
}
