import { Alert, Button, Card, Group, MultiSelect, Select, SimpleGrid, Stack, Text, TextInput, Title } from '@mantine/core'
import { useMutation, useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api, download, type ExplorerConnection, type ExplorerDatabase, type ExplorerTable, type ExplorerColumn } from '../api'
import { useSession } from '../session'
import './dashboard.css'
import { StatusBadge } from '../zeroui/components/StatusBadge/StatusBadge'
import { ArchiveGrid } from '../zeroui/ArchiveGrid'

type Source = { connection:string; database:string; schema:string; table:string; timestamp:string }
type Plan = { id:string; source:Source; fields:{name:string; kind:string; type:string}[]; cursor:string|null; host:string }
type Status = { message:string; failed:boolean; durationMs:number }
type Summary = { plans:Plan[]; activeIds:string[]; statuses:Record<string,Status|null>; capacity:number }
type Row = { id:number; observed:string; values:unknown[] }
type History = { lastPoll:string|null; lastChange:string|null; rows:Row[]; live?:{readUtc:string;values:unknown[]|null}|null }
const root = '/api/history'
const catalog = '/api/explorer/connections'
const show = (v:unknown) => v == null ? '—' : String(v).replace(/^(\d{4}-\d\d-\d\d)T/, '$1 ')
const local = (s?:string|null) => s ? new Date(s).toLocaleString() : 'Pending'
const label = (p:Plan) => [p.host,p.source.database,p.source.schema + '.' + p.source.table,p.source.timestamp].join(' / ')

function Setup({ done }:{done:(id:string)=>void}) {
  const [id,setId] = useState('')
  const [db,setDb] = useState('')
  const [target,setTarget] = useState('')
  const [stamp,setStamp] = useState('')
  const connections = useQuery({queryKey:['archive-sources'],queryFn:()=>api.get<ExplorerConnection[]>(catalog),staleTime:0})
  const path = catalog + '/' + encodeURIComponent(id)
  const databases = useQuery({queryKey:[path,'db'],queryFn:()=>api.get<ExplorerDatabase[]>(path+'/databases'),enabled:!!id})
  const params = '?database=' + encodeURIComponent(db)
  const tables = useQuery({queryKey:[path,db,'tables'],queryFn:()=>api.get<ExplorerTable[]>(path+'/tables'+params),enabled:!!db})
  const choices = tables.data?.map(t=>({label:t.schema+'.'+t.name,value:JSON.stringify([t.schema,t.name])})) ?? []
  const table = tables.data?.find(t=>JSON.stringify([t.schema,t.name])===target) ?? (choices.length===1 ? tables.data?.[0] : undefined)
  const columns = useQuery({queryKey:[path,db,table?.schema,table?.name],enabled:!!table,
    queryFn:()=>api.get<ExplorerColumn[]>(path+'/columns'+params+'&schema='+encodeURIComponent(table!.schema)+'&table='+encodeURIComponent(table!.name))})
  const stamps = columns.data?.filter(c=>['datetime','datetime2','smalldatetime','datetimeoffset'].includes(c.dataType)).map(c=>c.name) ?? []
  const timestamp = stamps.includes(stamp) ? stamp : stamps.length===1 ? stamps[0] : ''
  const start = useMutation({mutationFn:()=>api.post<Plan>(root+'/start',{connection:id,database:db,schema:table!.schema,table:table!.name,timestamp}),
    onSuccess:p=>done(p.id)})
  const error = connections.error || databases.error || tables.error || columns.error || start.error
  return <Card withBorder><Stack gap="sm">
    <Text fw={600}>Service collection · every second</Text>
    <SimpleGrid cols={{base:1,sm:2,lg:4}}>
      <Select label="SQL connection" placeholder="Saved source" searchable value={id||null} data={connections.data?.map(c=>({value:c.id,label:c.name}))}
        onChange={v=>{setId(v||'');setDb('');setTarget('');setStamp('')}}/>
      <Select label="Database" searchable value={db||null} data={databases.data?.filter(d=>!d.isSystem).map(d=>({value:d.name,label:d.name,disabled:!d.accessible}))}
        onChange={v=>{setDb(v||'');setTarget('');setStamp('')}}/>
      <Select label="Table or view" searchable data={choices} value={table?JSON.stringify([table.schema,table.name]):null}
        onChange={v=>{setTarget(v||'');setStamp('')}}/>
      <Select label="Source time" data={stamps} value={timestamp||null} onChange={v=>setStamp(v||'')}/>
    </SimpleGrid>
    {connections.data?.length===0 && <Text>Add a saved SQL connection in Data Explorer first.</Text>}
    {columns.data && <Text size="sm">All {columns.data.length} columns · {columns.data.map(c=>c.name).join(', ')}</Text>}
    <Text size="sm" c="dimmed">Add one approved table at a time. Other sources continue recording. Closing the window leaves collection running.</Text>
    {error && <Alert color="red">{error.message}</Alert>}
    <Group><Button disabled={!timestamp || !table} loading={start.isPending} onClick={()=>start.mutate()}>Start collection</Button></Group>
  </Stack></Card>
}

function Trend({rows,column,time}:{rows:Row[];column:number;time:number}) {
  const points = rows.map(r=>({x:Date.parse(String(r.values[time])),y:r.values[column]==null?NaN:Number(r.values[column])}))
    .filter(p=>Number.isFinite(p.x)).sort((a,b)=>a.x-b.x)
  const valid = points.filter(p=>Number.isFinite(p.y))
  if (!valid.length) return <Text size="sm" c="dimmed">No timed readings</Text>
  const lo = Math.min(...valid.map(p=>p.y)), hi = Math.max(...valid.map(p=>p.y))
  const first = points[0].x, end = points[points.length-1].x
  const x = (v:number) => first===end ? 150 : 5+290*(v-first)/(end-first)
  const y = (v:number) => hi===lo ? 40 : 72-64*(v-lo)/(hi-lo)
  const line = points.map((p,i)=>{
    if (!Number.isFinite(p.y)) return ''
    const previous = i && Number.isFinite(points[i-1].y) ? points[i-1].x : -Infinity
    const command = p.x-previous>2500?'M':'L'
    return command+x(p.x)+' '+y(p.y)
  }).join(' ')
  return <>
    <svg viewBox="0 0 300 80" role="img" aria-label={'Minimum '+lo+', maximum '+hi}>
      <path d="M5 8H295 M5 40H295 M5 72H295" stroke="#dee6ef" strokeDasharray="4 3"/>
      <path d={line} fill="none" stroke="currentColor" strokeWidth="2"/>
      {valid.map((p,i)=><circle key={i} cx={x(p.x)} cy={y(p.y)} r="1.8" fill="currentColor"><title>{new Date(p.x).toLocaleString()} · {p.y}</title></circle>)}
    </svg>
    <div className="scale"><span>{new Date(first).toLocaleTimeString()}</span><span>{new Date(end).toLocaleTimeString()}</span></div>
    <div className="scale"><span>Min {lo}</span><span>Max {hi}</span></div>
  </>
}

function ArchiveExport({plan}:{plan:Plan}) {
  const {license} = useSession()
  const dateInput = (d:Date) => new Date(d.getTime()-d.getTimezoneOffset()*60000).toISOString().slice(0,16)
  const [from,setFrom] = useState(()=>dateInput(new Date(Date.now()-86400000)))
  const [to,setTo] = useState(()=>dateInput(new Date(Date.now()+60000)))
  const [fields,setFields] = useState(()=>[plan.source.timestamp,...plan.fields.filter(f=>f.kind==='number'&&f.name!==plan.cursor&&f.name!==plan.source.timestamp).map(f=>f.name)].slice(0,6))
  const start = Date.parse(from), end = Date.parse(to)
  const valid = Number.isFinite(start)&&Number.isFinite(end)&&end>start&&end-start<=31*86400000&&fields.length>0
  const exportRows = useMutation({mutationFn:(format:'pdf'|'xlsx')=>download(root+'/'+plan.id+'/export',{
    format,from:new Date(start).toISOString(),to:new Date(end).toISOString(),columns:fields})})
  return <Card withBorder><Stack gap="sm">
    <Text fw={600}>Export saved machine records</Text>
    <Text size="sm" c="dimmed">Reports use the local archive even if SQL Server is offline. Filter by when PlantReport recorded the rows (local time shown here, UTC in the report). Source timestamps remain original. End time is exclusive.</Text>
    <SimpleGrid cols={{base:1,sm:2}}>
      <TextInput type="datetime-local" label="Archived from" value={from} onChange={e=>setFrom(e.currentTarget.value)}/>
      <TextInput type="datetime-local" label="Archived until" value={to} onChange={e=>setTo(e.currentTarget.value)}/>
    </SimpleGrid>
    <MultiSelect label="Source columns" searchable data={plan.fields.map(f=>f.name)} value={fields} onChange={setFields} maxValues={64}/>
    <Group>
      <Button disabled={!valid||fields.length>6||license?.readOnly||exportRows.isPending} onClick={()=>exportRows.mutate('pdf')}>PDF</Button>
      <Button variant="outline" disabled={!valid||license?.readOnly||exportRows.isPending} onClick={()=>exportRows.mutate('xlsx')}>Excel</Button>
    </Group>
    <Text size="xs" c="dimmed">Maximum 31 days per request; PDF up to 6 source columns and Excel up to 64. Large exports require a smaller period.</Text>
    {exportRows.error && <Alert color="red">{exportRows.error.message}</Alert>}
    {exportRows.data && <Text size="sm" c="teal">{exportRows.data}</Text>}
  </Stack></Card>
}

function Readings({plan,active,status}:{plan:Plan;active:boolean;status:Status|null|undefined}) {
  const [pages,setPages] = useState<number[]>([])
  const before = pages.at(-1)
  const history = useQuery({queryKey:['history',plan.id,before],staleTime:0,
    queryFn:()=>api.get<History>(root+'/'+plan.id+(before?'?before='+before:'')),refetchInterval:active&&!before?1000:false,gcTime:0})
  const rows = history.data?.rows ?? []
  const current = rows[0]
  const live = active&&!before ? history.data?.live : null
  const currentValues = live ? live.values : current?.values
  const eventTable = /alarm|audit|event/i.test(plan.source.table)
  const parameters = plan.fields.map((f,i)=>({f,i})).filter(({f})=>
    (f.kind==='number'||f.kind==='bool') && f.name!==plan.cursor && !/^(id|recordid|rowid|sequence|index)$/i.test(f.name))
  const time = plan.fields.findIndex(f=>f.name===plan.source.timestamp)
  const age = (s?:string|null)=>s ? history.dataUpdatedAt-Date.parse(s) : Infinity
  const stale = active && (age(history.data?.lastPoll)>5000 || age(live?.readUtc)>5000)
  const quiet = active && age(history.data?.lastChange)>30000
  const state = history.error?'Service unavailable':before?'Historical page':!active?'Archived':status?.failed?'Read failed':!history.data?.lastPoll?'Waiting for SQL':stale?'Read overdue':quiet?'Connected · no new rows':'Receiving'
  return <>
    <Card withBorder>
      <Group justify="space-between">
        <Text fw={600}>{plan.source.schema}.{plan.source.table}</Text>
        <StatusBadge label={state} variant={state==='Receiving'?'running':state==='Read failed'||state==='Service unavailable'?'critical':before||!active?'offline':'warning'} styleType="pill" />
      </Group>
      <SimpleGrid cols={{base:1,sm:3}} mt="sm">
        <div><Text size="xs" c="dimmed">{live?'Latest SQL source timestamp':'Archived source timestamp'}</Text>{show(currentValues?.[time])}</div>
        <div><Text size="xs" c="dimmed">Archived at · local time</Text>{local(current?.observed)}</div>
        <div><Text size="xs" c="dimmed">Last successful archive read</Text>{local(history.data?.lastPoll)}</div>
      </SimpleGrid>
      {active && !before && <Text size="sm" c="dimmed" mt="xs">{live?('Live SQL snapshot read '+local(live.readUtc)+(live.values?'':' · source has no rows')):'Waiting for live SQL snapshot · archived values shown below'}</Text>}
      {active && status && <Text c={status.failed?'red':'dimmed'} size="sm" mt="xs">{status.message} · {status.durationMs} ms</Text>}
    </Card>
    {history.error && <Alert color="red">History unavailable. Displayed values may be stale. {history.error.message}</Alert>}
    {!plan.cursor && <Alert color="yellow">Window mode · latest 100 source rows per read. Without an increasing identity key, identical replacements or bursts can be missed.</Alert>}
    <Group justify="space-between">
      <Text fw={600}>{eventTable?'Event history': 'Process readings'} · {rows.length} loaded records</Text>
      <Group gap="xs">
        <Button variant="default" disabled={rows.length<120} onClick={()=>setPages([...pages,rows[rows.length-1].id])}>Older</Button>
        <Button variant="default" disabled={!before} onClick={()=>setPages(pages.slice(0,-1))}>Newer</Button>
        <Button variant="light" disabled={!before} onClick={()=>setPages([])}>Latest</Button>
      </Group>
    </Group>
    {eventTable ? <Alert color="blue">Event table · use the recorded event list below. Event data is not a continuous process signal.</Alert> :
      parameters.length===0 ? <Alert color="blue">No numeric or Boolean process parameters detected. All original fields remain available in the record list.</Alert> :
    <div className="sensor-grid">
      {parameters.map(({f,i})=><article key={f.name}>
        <div className="scale"><strong>{f.name}</strong><span>{f.type}</span></div>
        <div className="reading">{show(currentValues?.[i])}</div>
        {f.kind==='number' && f.name!==plan.cursor && <Trend rows={rows} time={time} column={i}/>}
      </article>)}
    </div>}
    <Text size="xs" c="dimmed">Automatic parameter suggestions use SQL types and names; confirm engineering meaning and units at commissioning. Charts use archived source times, which may lag the live snapshot during backfill. Gaps longer than 2.5 seconds are left open. A read every second does not create missing source records.</Text>
    <ArchiveExport plan={plan}/>
    <ArchiveGrid key={before??0} rows={rows.map(r=>({ id:r.id, observed:local(r.observed), values:r.values.map(show) }))} columns={plan.fields.map(f=>f.name)} />
  </>
}

export default function Dashboard() {
  const {user,license} = useSession()
  const [chosen,choose] = useState('')
  const [edit,setEdit] = useState(false)
  const summary = useQuery({queryKey:['archive'],queryFn:()=>api.get<Summary>(root+'/'),refetchInterval:1000,staleTime:0})
  const stop = useMutation({mutationFn:(id:string)=>api.post(root+'/'+id+'/pause'),onSuccess:()=>summary.refetch()})
  const data = summary.data
  const plan = data?.plans.find(p=>p.id===(chosen||data.activeIds[0])) ?? data?.plans[0]
  const admin = user.role==='Admin'
  return <Stack>
    <Group justify="space-between">
      <div><Title order={2}>Process dashboard</Title><Text c="dimmed" size="sm">Live SQL readings · persistent history · independent sources</Text></div>
      {admin && data && <Group>
        {plan && data.activeIds.includes(plan.id) && <Button color="orange" variant="light" loading={stop.isPending} onClick={()=>stop.mutate(plan.id)}>Pause selected source</Button>}
        {!license?.readOnly && plan && <Button onClick={()=>setEdit(!edit)}>{edit?'Close settings':'Add or resume source'}</Button>}
      </Group>}
    </Group>
    {(summary.error || stop.error) && <Alert color="red">Service status unavailable. Treat readings as stale. {summary.error?.message || stop.error?.message}</Alert>}
    {data && <Text size="sm" c="dimmed">{data.activeIds.length} accessible recording sources · system capacity {data.capacity}</Text>}
    {data && admin && !license?.readOnly && (edit || !plan) && <Setup done={id=>{choose(id);setEdit(false);void summary.refetch()}}/>}
    {data && !plan && !admin && <Text>No accessible archives. Ask the site administrator to configure a shared source.</Text>}
    {data && plan && <>
      <Select label="Machine data source" searchable allowDeselect={false} value={plan.id} onChange={v=>choose(v||'')}
        data={data.plans.map(p=>({value:p.id,label:(data.activeIds.includes(p.id)?'Recording · ':'Archived · ')+label(p)}))}/>
      <Readings key={plan.id} plan={plan} active={data.activeIds.includes(plan.id)} status={data.statuses[plan.id]}/>
    </>}
  </Stack>
}
