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
  Skeleton,
  Stack,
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
import { useDeferredValue, useEffect, useMemo, useRef, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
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

type DiagnosticTarget = { id: string; database: string; schema: string; table: string }
type DiagnosticStep = { state: 'passed'|'failed'|'skipped'; message: string }
type DiagnosticResult = { principal: string|null; login: DiagnosticStep; database: DiagnosticStep; table: DiagnosticStep }

type TableRef = { schema: string; name: string }
const tableKey = (t: TableRef) => `${t.schema}.${t.name}`

export default function ExplorerPage() {
  const { user, license } = useSession()
  const qc = useQueryClient()
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const [connectionId, setConnectionId] = useState<string | null>(()=>params.get('connection'))
  const [serverInfo, setServerInfo] = useState<Record<string, ServerInfo>>({})
  const [database, setDatabase] = useState<string | null>(()=>params.get('database'))
  const [table, setTable] = useState<TableRef | null>(()=>{const schema=params.get('schema'), name=params.get('table');return schema&&name?{schema,name}:null})
  const [selected, setSelected] = useState<string[]>([])
  const [filterColumn, setFilterColumn] = useState<string | null>(null)
  const [filterText, setFilterText] = useState('')
  const [preview, setPreview] = useState<{result:PreviewResult; key:string} | null>(null)
  const [showColumns,setShowColumns] = useState(false)
  const [stamp,setStamp] = useState('')
  const [formOpen, setFormOpen] = useState(false)
  const [busyExport, setBusyExport] = useState<string | null>(null)

  const [diagnosticTarget,setDiagnosticTarget] = useState<DiagnosticTarget|null>(null)
  const diagnostics = useMutation({mutationFn:(target:DiagnosticTarget)=>{
    const {id,...selection}=target
    return api.post<DiagnosticResult>(`${base}/${id}/diagnostics`,selection)
  }})
  const openDiagnostics = (source:ExplorerConnection) => {
    diagnostics.reset()
    setDiagnosticTarget({id:source.id,database:(source.id===connectionId ? database : null) ?? source.database ?? '',
      schema:source.id===connectionId ? table?.schema ?? 'dbo' : 'dbo',table:source.id===connectionId ? table?.name ?? '' : ''})
  }
  const closeDiagnostics = () => {if(!diagnostics.isPending){setDiagnosticTarget(null);diagnostics.reset()}}
  const [editing, setEditing] = useState<ExplorerConnection | null>(null)
  const saveDefault = useMutation({
    mutationFn: (id: string) => api.put(`${base}/${id}/default`, {}),
    onSuccess: () => { qc.invalidateQueries({ queryKey: keys.connections }); notifyOk('Default connection saved.') },
    onError: notifyError,
  })
  const connections = useQuery({ queryKey: keys.connections, queryFn: () => api.get<ExplorerConnection[]>(base) })
  const connection = connections.data?.find((c) => c.id === connectionId) ?? null
  useEffect(()=>{
    if (!connectionId && connections.data?.length) {
      const first=connections.data[0]
      setConnectionId(first.id)
      setDatabase(first.database)
    }
  },[connectionId,connections.data])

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

  const initialized = useRef('')
  useEffect(()=>{
    if (!connectionId || !database || !table || !columns.data) return
    const key=JSON.stringify([connectionId,database,table.schema,table.name])
    if(initialized.current===key)return
    initialized.current=key
    setSelected(columns.data.filter(c=>c.kind!=='binary').map(c=>c.name))
  },[connectionId,database,table,columns.data])

  const selection = () => ({
    database: database!,
    schema: table!.schema,
    table: table!.name,
    filter: filterColumn && filterText.trim() ? { column: filterColumn, contains: filterText } : null,
    // keep catalog order regardless of click order
    columns: (columns.data ?? []).filter((c) => selected.includes(c.name)).map((c) => c.name),
  })

  const selectionKey=JSON.stringify([connectionId,selectionSafe()])
  function selectionSafe() { return table && database ? selection() : null }
  const visiblePreview=preview?.key===selectionKey?preview.result:null
  const runPreview = useMutation({
    mutationFn: async () => ({result:await api.post<PreviewResult>(`${base}/${connectionId}/preview`, selection()),key:selectionKey}),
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
    setDatabase(connections.data?.find(c=>c.id===id)?.database ?? null)
    setTable(null)
    initialized.current=''
    setSelected([])
    setStamp('')
    setFilterColumn(null)
    setFilterText('')
    setPreview(null)
    runPreview.reset()
  }
  function chooseDatabase(db: string) {
    if (db === database) return
    setDatabase(db)
    setTable(null)
    initialized.current=''
    setSelected([])
    setStamp('')
    setFilterColumn(null)
    setFilterText('')
    setPreview(null)
    runPreview.reset()
  }
  function chooseTable(t: TableRef) {
    if (table && tableKey(t) === tableKey(table)) return
    setTable(t)
    setShowColumns(false)
    initialized.current=''
    setSelected([])
    setStamp('')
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

  const info = connectionId ? serverInfo[connectionId] : undefined
  const times = (columns.data ?? []).filter(c => ['datetime','datetime2','datetimeoffset','smalldatetime'].includes(c.dataType)).map(c => c.name)
  const history = useQuery({queryKey:['archive'],queryFn:()=>api.get<{plans:{id:string;source:{connection:string;database:string;schema:string;table:string;timestamp:string}}[];activeIds:string[]}>('/api/history/'),staleTime:0,enabled:!!table})
  const matching = history.data?.plans.filter(p=>p.source.connection===connectionId&&p.source.database===database&&p.source.schema===table?.schema&&p.source.table===table?.name) ?? []
  const running=matching.filter(p=>history.data?.activeIds.includes(p.id))
  const existing=running.length===1?running[0]:matching.length===1?matching[0]:undefined
  const timestamp=times.includes(stamp)?stamp:existing&&times.includes(existing.source.timestamp)?existing.source.timestamp:times.length===1?times[0]:''
  const active=matching.find(p=>p.source.timestamp===timestamp&&history.data?.activeIds.includes(p.id)) ?? (running.length===1?running[0]:undefined)
  const startCollection=useMutation({mutationFn:()=>api.post<{id:string}>('/api/history/start',{connection:connectionId,database,schema:table!.schema,table:table!.name,timestamp}),
    onSuccess:p=>{void qc.invalidateQueries({queryKey:['archive']});navigate('/dashboard?source='+encodeURIComponent(p.id))},onError:notifyError})
  const filterReady=(!filterColumn&&!filterText.trim())||!!(filterColumn&&filterText.trim())
  const busy=runPreview.isPending||!!busyExport||startCollection.isPending
  const restricted = databases.data?.filter(d => !d.isSystem && !d.accessible && d.state === 'ONLINE').map(d => d.name) ?? []
  const noConnections = connections.data?.length === 0

  return (
    <Stack>
      <Group justify="space-between" align="flex-end">
        <div>
          <Title order={2}>Data Explorer</Title>
          <Text c="dimmed" size="sm">
            Select your machine data once. Preview, filter, export or open live monitoring.
          </Text>
        </div>
        {!noConnections && <Button leftSection={<IconPlus size={16} />} onClick={() => setFormOpen(true)} data-testid="new-connection">New connection</Button>}
      </Group>

      {editing && (
        <Modal opened onClose={()=>setEditing(null)} title="Edit connection" size="lg">
          <ConnectionForm key={editing.id} existing={editing} isAdmin={user.role === 'Admin'}
            onCancel={() => setEditing(null)} onConnected={(result) => { onConnected(result); setEditing(null) }} />
        </Modal>
      )}
      {connections.isLoading ? (
        <Skeleton h={60} />
      ) : connections.error ? (
        <Alert color="red">{connections.error.message}</Alert>
      ) : noConnections ? (
        <Card withBorder padding="lg" className="connection-empty">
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
                        {user.role==='Admin' && <Menu.Item leftSection={<IconShieldCheck size={14} />} onClick={()=>openDiagnostics(c)}>
                          Access diagnostics
                        </Menu.Item>}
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
            <Modal opened={!!diagnosticTarget} onClose={closeDiagnostics} title="SQL access diagnostics" size="lg">
        {diagnosticTarget && <Stack>
          <Text size="sm" c="dimmed">Tests the saved PlantReport connection without changing SQL or granting access. The table read does not display any source values.</Text>
          <TextInput label="Database" value={diagnosticTarget.database} maxLength={128} disabled={diagnostics.isPending}
            onChange={e=>{setDiagnosticTarget({...diagnosticTarget,database:e.currentTarget.value});diagnostics.reset()}}/>
          <TextInput label="Schema" value={diagnosticTarget.schema} maxLength={128} disabled={diagnostics.isPending}
            onChange={e=>{setDiagnosticTarget({...diagnosticTarget,schema:e.currentTarget.value});diagnostics.reset()}}/>
          <TextInput label="Table or view (optional)" value={diagnosticTarget.table} maxLength={128} disabled={diagnostics.isPending}
            onChange={e=>{setDiagnosticTarget({...diagnosticTarget,table:e.currentTarget.value});diagnostics.reset()}}/>
          <Button onClick={()=>diagnostics.mutate(diagnosticTarget)} loading={diagnostics.isPending}
            disabled={!!diagnosticTarget.table.trim()&&(!diagnosticTarget.database.trim()||!diagnosticTarget.schema.trim())}>Run read-only checks</Button>
          {diagnostics.error && <Alert color="red">{diagnostics.error.message}</Alert>}
          {diagnostics.data && <>
            <Text size="sm" fw={600}>SQL identity: {diagnostics.data.principal ?? 'Not confirmed'}</Text>
            {([{key:'login',label:'SQL login'},{key:'database',label:'Database access'},{key:'table',label:'Table read'}] as const).map(({key,label})=>{
              const step=diagnostics.data[key]
              return <Alert key={key} title={label+' · '+step.state} color={step.state==='passed'?'green':step.state==='failed'?'red':'gray'}>
                {step.message}
              </Alert>
            })}
          </>}
        </Stack>}
      </Modal>

      {connectionId && connections.data && !connection && <Alert color="orange">The selected saved connection is unavailable. Choose an accessible connection above.</Alert>}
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
                <Anchor size="sm" onClick={() => { setTable(null); initialized.current=''; setSelected([]); setStamp(''); setFilterColumn(null); setFilterText(''); setPreview(null) }}>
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
          <div className="explorer-workspace"><div className="explorer-catalog">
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
          </div><div className="explorer-results">
          {user.role==='Admin' && database && <Group justify="flex-end">
            <Button size="xs" variant="default" onClick={()=>openDiagnostics(connection)}>Access diagnostics</Button>
          </Group>}
          {table && <Card withBorder padding="sm"><Stack gap="xs">
            <Group justify="space-between"><Text fw={600} size="sm">Machine monitoring</Text>
              {active ? <Button size="xs" onClick={()=>navigate('/dashboard?source='+encodeURIComponent(active.id))}>Open dashboard</Button> :
                user.role==='Admin'&&!license?.readOnly&&<Button size="xs" disabled={!timestamp||busy||history.isLoading||!!history.error} loading={startCollection.isPending} onClick={()=>startCollection.mutate()}>Start collection</Button>}
            </Group>
            {!active && times.length>1 && !timestamp && !columns.isLoading && <Text size="sm" c="dimmed">Choose the source timestamp below to enable Start collection.</Text>}
            {history.error && <Text size="xs" c="red">{history.error.message}</Text>}
            {!active&&user.role==='Admin'&&!license?.readOnly&&times.length>1&&!existing&&<Select label="Recording time column (one-time setup)" data={times} value={timestamp||null} onChange={v=>setStamp(v||'')} searchable/>}
            {!active&&user.role==='Admin'&&!license?.readOnly&&times.length>1&&existing&&!times.includes(existing.source.timestamp)&&<Select label="Recording time column (schema changed)" data={times} value={timestamp||null} onChange={v=>setStamp(v||'')}/>}
            {!times.length&&!columns.isLoading&&<Text size="xs" c="dimmed">This table has no supported recording time column. Preview and export are still available.</Text>}
            {timestamp&&<Text size="xs" c="dimmed">{active?'Recording in background':'Full source history, independent of preview filters'}</Text>}
            <Button variant="subtle" size="xs" disabled={busy} onClick={()=>navigate('/reports?'+new URLSearchParams({connection:connection.id,database:database!,table:tableKey(table)}).toString())}>Open report layouts for this source</Button>
          </Stack></Card>}
          {table && <Card withBorder padding="sm"><Stack gap="xs">
            <Group justify="space-between"><div><Text fw={600}>{tableKey(table)}</Text><Text size="xs" c="dimmed">{selected.length} of {columns.data?.length ?? 0} columns selected</Text></div>
              <Button variant="default" size="xs" onClick={()=>setShowColumns(v=>!v)}>{showColumns?'Hide columns':'Choose columns'}</Button></Group>
            {showColumns && <ColumnPicker
              columns={columns.data}
              loading={columns.isLoading}
              error={columns.error?.message}
              hasTable={!!table}
              selected={selected}
              onChange={(cols) => {
                setSelected(cols)
                setPreview(null)
              }}
            />}
            <Group justify="space-between"><Text fw={600} size="sm">Record filter</Text><Button size="xs" variant="subtle" onClick={()=>{setFilterColumn(null);setFilterText('');setPreview(null)}}>Clear</Button></Group>
            <Group align="end">
              <Select label="Filter column" placeholder="Any record" clearable value={filterColumn}
                onChange={(value) => { setFilterColumn(value); if(!value)setFilterText(''); setPreview(null) }}
                data={(columns.data ?? []).filter((column) =>
                  ['char', 'nchar', 'varchar', 'nvarchar', 'text', 'ntext'].includes(column.dataType)).map((column) => column.name)} />
              <TextInput label="Contains text" value={filterText} maxLength={500} disabled={!filterColumn}
                onChange={(event) => { setFilterText(event.currentTarget.value); setPreview(null) }} />
            </Group>
            <Text size="xs" c="dimmed">Applies to preview and SQL exports only. Monitoring records the complete approved source.</Text>
            {!filterReady && <Text size="xs" c="orange">Choose a column and enter text, or clear the filter.</Text>}
            <Group justify="space-between">
              <Text size="xs" c="dimmed">{selected.length===0?'Choose columns to preview.':'Read-only SQL preview'}</Text>
              <Group gap="xs">
                <Button
                  leftSection={<IconEye size={16} />}
                  onClick={() => runPreview.mutate()}
                  loading={runPreview.isPending}
                  disabled={selected.length === 0 || busy || !filterReady}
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
                  disabled={selected.length === 0 || busy || !filterReady || license?.readOnly}
                >
                  PDF
                </Button>
                <Button
                  variant="light"
                  color="green"
                  leftSection={<IconFileSpreadsheet size={16} />}
                  onClick={() => exportAs('xlsx')}
                  loading={busyExport === 'xlsx'}
                  disabled={selected.length === 0 || busy || !filterReady || license?.readOnly}
                >
                  Excel
                </Button>
              </Group>
            </Group>
          </Stack></Card>}
          {runPreview.error && <Alert color="red" title="Preview failed">{runPreview.error.message}</Alert>}
          {runPreview.isPending && !visiblePreview && <Skeleton h={240} />}
          {visiblePreview && <PreviewTable preview={visiblePreview} />}
          {!table && <Card withBorder padding="xl"><Text c="dimmed">Choose a database and table to view records.</Text></Card>}
          </div></div>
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
    <Card padding="xs" data-testid="column-list">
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
        <ScrollArea h={216} type="auto" offsetScrollbars>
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
                      No records match the current selection.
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
