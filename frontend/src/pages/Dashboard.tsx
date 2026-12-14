import { Alert, Button, Card, Group, MultiSelect, SegmentedControl, Select, SimpleGrid, Stack, Text, TextInput, Title } from '@mantine/core'
import { useMutation, useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { api, download } from '../api'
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
const show = (v:unknown) => v == null ? '—' : String(v).replace(/^(\d{4}-\d\d-\d\d)T/, '$1 ')
const local = (s?:string|null) => s ? new Date(s).toLocaleString() : 'Pending'
const label = (p:Plan) => [p.source.database,p.source.schema + '.' + p.source.table,p.host].join(' / ')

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

function EventCounts({rows,time}:{rows:Row[];time:number}) {
  const buckets = new Map<number,number>()
  for (const row of rows) {
    const stamp = Date.parse(String(row.values[time]))
    if (!Number.isFinite(stamp)) continue
    const hour = Math.floor(stamp/3600000)*3600000
    buckets.set(hour,(buckets.get(hour)??0)+1)
  }
  const values = [...buckets].sort((a,b)=>a[0]-b[0]).slice(-12)
  if (!values.length) return <Alert color="blue">No archived events with a valid source time yet. Event counts appear after dated events are collected.</Alert>
  const max = Math.max(...values.map(([,n])=>n))
  return <Card withBorder>
    <Text fw={600}>Events per hour</Text>
    <Text size="xs" c="dimmed">Latest loaded records, grouped by source time. Not a count of the full archive.</Text>
    <svg viewBox="0 0 360 70" role="img" aria-label="Event counts for up to 12 loaded source hours" style={{maxWidth:480,width:'100%'}}>
      {values.map(([hour,count],i)=>{const height=52*count/max;return <rect key={hour} x={i*30+4} y={60-height} width="22" height={height} fill="#1864ab">
        <title>{new Date(hour).toLocaleString()} · {count} events</title>
      </rect>})}
    </svg>
  </Card>
}

function ArchiveExport({plan,fields}:{plan:Plan;fields:string[]}) {
  const {license} = useSession()
  const dateInput = (d:Date) => new Date(d.getTime()-d.getTimezoneOffset()*60000).toISOString().slice(0,16)
  const [from,setFrom] = useState(()=>dateInput(new Date(Date.now()-86400000)))
  const [to,setTo] = useState(()=>dateInput(new Date(Date.now()+60000)))
  const start = Date.parse(from), end = Date.parse(to)
  const valid = Number.isFinite(start)&&Number.isFinite(end)&&end>start&&end-start<=31*86400000&&fields.length>0
  const range = () => ({from:new Date(start).toISOString(),to:new Date(end).toISOString(),columns:fields})
  const previewKey = JSON.stringify([plan.id,from,to,fields])
  const preview = useMutation({mutationFn:async ()=>({key:previewKey, result:await api.post<{columns:{title:string}[];rows:unknown[][]}>(root+'/'+plan.id+'/preview',{...range(),format:'xlsx'})})})
  const visible = preview.data?.key===previewKey ? preview.data.result : null
  const exportRows = useMutation({mutationFn:(format:'pdf'|'xlsx')=>download(root+'/'+plan.id+'/export',{
    format,...range()})})
  return <Card withBorder><Stack gap="sm">
    <Text fw={600}>Report for this machine</Text>
    <Text size="sm" c="dimmed">Reports use the local archive even if SQL Server is offline. Filter by when PlantReport recorded the rows (local time shown here, UTC in the report). Source timestamps remain original. End time is exclusive.</Text>
    <SimpleGrid cols={{base:1,sm:2}}>
      <TextInput type="datetime-local" label="Archived from" value={from} onChange={e=>setFrom(e.currentTarget.value)}/>
      <TextInput type="datetime-local" label="Archived until" value={to} onChange={e=>setTo(e.currentTarget.value)}/>
    </SimpleGrid>
    <Group>
      <Button variant="light" disabled={!valid||preview.isPending} onClick={()=>preview.mutate()}>Preview</Button>
      <Button disabled={!valid||fields.length>12||license?.readOnly||exportRows.isPending} onClick={()=>exportRows.mutate('pdf')}>PDF</Button>
      <Button variant="outline" disabled={!valid||license?.readOnly||exportRows.isPending} onClick={()=>exportRows.mutate('xlsx')}>Excel</Button>
    </Group>
    <Text size="xs" c="dimmed">Maximum 31 days per request; PDF up to 12 source columns and Excel up to 64. Large exports require a smaller period.</Text>
    {preview.error && <Alert color="red">{preview.error.message}</Alert>}
    {visible && (visible.rows.length ? <>
      <Text size="xs" c="dimmed">First {visible.rows.length} matching archived rows</Text>
      <ArchiveGrid key={previewKey} rows={visible.rows.map((values,i)=>({id:i,observed:local(String(values[0])),values:values.slice(1).map(show)}))} columns={visible.columns.slice(1).map(c=>c.title)} />
    </> : <Text size="sm">No archived rows in this period.</Text>)}
    {exportRows.error && <Alert color="red">{exportRows.error.message}</Alert>}
    {exportRows.data && <Text size="sm" c="teal">{exportRows.data}</Text>}
  </Stack></Card>
}

function Readings({plan,active,status}:{plan:Plan;active:boolean;status:Status|null|undefined}) {
  const {user} = useSession()
  const preferenceKey = 'plantreport.operator.columns:'+encodeURIComponent(user.userName)+':'+plan.id
  const [pages,setPages] = useState<number[]>([])
  const [view,setView] = useState('live')
  const eventTable = /alarm|audit|event/i.test(plan.source.table)
  const suggested = plan.fields.filter(f=>f.name!==plan.cursor&&f.name!==plan.source.timestamp&&!/^(id|recordid|rowid|sequence|index)$/i.test(f.name))
  const [fields,setFields] = useState<string[]>(()=>{
    try {
      const saved:unknown = JSON.parse(localStorage.getItem(preferenceKey) ?? 'null')
      if (Array.isArray(saved) && saved.every((name):name is string=>typeof name==='string'&&plan.fields.some(f=>f.name===name)))
        return [...new Set(saved)].slice(0,64)
    } catch { /* Use defaults if the browser cannot read preferences. */ }
    const defaults = eventTable ? suggested.slice(0,5) : suggested.filter(f=>f.kind==='number'||f.kind==='bool').slice(0,11)
    return [...new Set([plan.source.timestamp,...defaults.map(f=>f.name)])]
  })
  const chooseFields = (names:string[])=>{
    setFields(names)
    try { localStorage.setItem(preferenceKey,JSON.stringify(names)) } catch { /* Selection still works in this session. */ }
  }
  const selected = fields.filter(field=>plan.fields.some(f=>f.name===field))
  const before = pages.at(-1)
  const history = useQuery({queryKey:['history',plan.id,before],staleTime:0,
    queryFn:()=>api.get<History>(root+'/'+plan.id+(before?'?before='+before:'')),refetchInterval:active&&!before?1000:false,gcTime:0})
  const rows = history.data?.rows ?? []
  const current = rows[0]
  const live = active&&!before ? history.data?.live : null
  const currentValues = live ? live.values : current?.values
  const parameters = selected.filter(name=>name!==plan.source.timestamp).map(name=>{
    const i=plan.fields.findIndex(f=>f.name===name)
    return {f:plan.fields[i],i}
  })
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
    <MultiSelect label="Show and export these columns" searchable data={plan.fields.map(f=>f.name)} value={selected}
      maxValues={64} onChange={chooseFields}/>
    <SegmentedControl value={view} onChange={v=>{setView(v);if(v==='live')setPages([])}} data={[{value:'live',label:eventTable?'Events':'Live values'},{value:'history',label:'History'}]}/>
    {view==='history' && <Group justify="space-between">
      <Text fw={600}>Historical records · {rows.length} loaded</Text>
      <Group gap="xs">
        <Button variant="default" disabled={rows.length<120} onClick={()=>setPages([...pages,rows[rows.length-1].id])}>Older</Button>
        <Button variant="default" disabled={!before} onClick={()=>setPages(pages.slice(0,-1))}>Newer</Button>
        <Button variant="light" disabled={!before} onClick={()=>setPages([])}>Latest</Button>
      </Group>
    </Group>}
    {view==='live' && eventTable && <EventCounts rows={rows} time={time}/>}
    {view==='live' && !eventTable && (parameters.length===0 ? <Alert color="blue">Select columns above to display their readings.</Alert> :
    <div className="sensor-grid">
      {parameters.map(({f,i})=><article key={f.name}>
        <div className="scale"><strong>{f.name}</strong><span>{f.type}</span></div>
        <div className="reading">{show(currentValues?.[i])}</div>
        {f.kind==='number' && f.name!==plan.cursor && <Trend rows={rows} time={time} column={i}/>}
      </article>)}
    </div>)}
    {view==='live'&&!eventTable&&<Text size="xs" c="dimmed">Automatic parameter suggestions use SQL types and names; confirm engineering meaning and units at commissioning. Charts use archived source times, which may lag the live snapshot during backfill. Gaps longer than 2.5 seconds are left open. A read every second does not create missing source records.</Text>}
    <ArchiveExport plan={plan} fields={selected}/>
    {(view==='history'||(view==='live'&&eventTable)) && <ArchiveGrid key={before??0} rows={rows.map(r=>({ id:r.id, observed:local(r.observed), values:selected.map(name=>show(r.values[plan.fields.findIndex(f=>f.name===name)])) }))} columns={selected} />}
  </>
}

export default function Dashboard() {
  const {user,license} = useSession()
  const navigate=useNavigate()
  const [params,setParams]=useSearchParams()
  const chosen=params.get('source')??''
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
        {!license?.readOnly && <Button variant="default" onClick={()=>navigate('/explorer')}>Configure sources</Button>}
      </Group>}
    </Group>
    {(summary.error || stop.error) && <Alert color="red">Service status unavailable. Treat readings as stale. {summary.error?.message || stop.error?.message}</Alert>}
    {data && <Text size="sm" c="dimmed">{data.activeIds.length} accessible recording sources · system capacity {data.capacity}</Text>}
    {data && !plan && admin && !license?.readOnly && <Card withBorder><Text c="dimmed">No configured machine data. Choose the source in Data Explorer and start collection there.</Text><Button mt="sm" onClick={()=>navigate('/explorer')}>Open Data Explorer</Button></Card>}
    {data && !plan && (!admin||license?.readOnly) && <Text>No accessible archives. Ask the site administrator to configure a shared source.</Text>}
    {data && plan && <>
      <Select label="Machine data source" searchable allowDeselect={false} value={plan.id} onChange={v=>{if(v)setParams({source:v})}}
        data={data.plans.map(p=>({value:p.id,label:(data.activeIds.includes(p.id)?'Recording · ':'Archived · ')+label(p)}))}/>
      {admin && <Button variant="subtle" size="xs" onClick={()=>navigate('/explorer?'+new URLSearchParams({connection:plan.source.connection,database:plan.source.database,schema:plan.source.schema,table:plan.source.table}).toString())}>Open selected source in Data Explorer</Button>}
      <Readings key={plan.id} plan={plan} active={data.activeIds.includes(plan.id)} status={data.statuses[plan.id]}/>
    </>}
  </Stack>
}
