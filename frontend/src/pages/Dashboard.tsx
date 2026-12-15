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

const displayValue = (n:number) => new Intl.NumberFormat(undefined,{maximumSignificantDigits:5}).format(n)
const clockLabel = (n:number) => new Date(n).toLocaleTimeString([], {hour:'2-digit',minute:'2-digit',second:'2-digit'})

function Trend({rows,column,time,name}:{rows:Row[];column:number;time:number;name:string}) {
  const points = rows.map(r=>{
    const value=r.values[column]
    return {x:Date.parse(String(r.values[time])),y:typeof value==='number'||(typeof value==='string'&&value.trim()!=='')?Number(value):NaN}
  }).filter(p=>Number.isFinite(p.x)).sort((a,b)=>a.x-b.x)
  const valid = points.filter(p=>Number.isFinite(p.y))
  if (!valid.length) return <Text size="sm" c="dimmed">No numeric readings with a valid source time yet.</Text>
  const lo = Math.min(...valid.map(p=>p.y)), hi = Math.max(...valid.map(p=>p.y))
  const first = points[0].x, end = points[points.length-1].x
  const x = (v:number) => first===end ? 235 : 64+342*(v-first)/(end-first)
  const y = (v:number) => hi===lo ? 63 : 108-90*(v-lo)/(hi-lo)
  const levels = hi===lo ? [hi] : [lo,(lo+hi)/2,hi]
  const stamps = first===end ? [first] : end-first>30000 ? [first,(first+end)/2,end] : [first,end]
  const line = points.map((p,i)=>{
    if (!Number.isFinite(p.y)) return ''
    const previous = i>0 && Number.isFinite(points[i-1].y) ? points[i-1].x : -Infinity
    const command = p.x-previous>2500?'M':'L'
    return command+x(p.x)+' '+y(p.y)
  }).join(' ')
  return <>
    <svg viewBox="0 0 430 142" role="img" aria-label={name+' readings by source time'}
      style={{display:'block',width:'100%',height:'auto'}}>
      <path d="M64 18V108H406" fill="none" stroke="#8a98a8"/>
      {levels.map(v=><g key={v}>
        <path d={`M64 ${y(v)}H406`} stroke="#dee6ef" strokeDasharray="4 3"/>
        <text x="57" y={y(v)+3} fontSize="11" textAnchor="end" fill="#46586c">{displayValue(v)}</text>
      </g>)}
      {stamps.map((stamp,i)=><text key={i} x={x(stamp)} y="130" fontSize="11" textAnchor={stamps.length===1?'middle':i===0?'start':i===stamps.length-1?'end':'middle'} fill="#46586c">{clockLabel(stamp)}</text>)}
      <path d={line} fill="none" stroke="#1864ab" strokeWidth="2"/>
      {valid.map((p,i)=><circle key={i} cx={x(p.x)} cy={y(p.y)} r="2" fill="#1864ab"><title>{new Date(p.x).toLocaleString()} · {p.y}</title></circle>)}
    </svg>
    <div className="scale"><span>{new Date(first).toLocaleDateString()} · Source time</span><span>{valid.length} readings shown</span></div>
  </>
}

function ArchiveExport({plan,fields,latestTime}:{plan:Plan;fields:string[];latestTime:unknown}) {
  const {license,user} = useSession()
  const navigate = useNavigate()
  const dateInput = (d:Date) => new Date(d.getTime()-d.getTimezoneOffset()*60000).toISOString().slice(0,16)
  const [clock,setClock] = useState('machine')
  const [from,setFrom] = useState(()=>dateInput(new Date(Date.now()-86400000)))
  const [to,setTo] = useState(()=>dateInput(new Date(Date.now()+60000)))
  // A Z suffix here is only for validating calendar values and duration. Never send a converted value for a machine-clock filter.
  const start = Date.parse(clock==='machine'?from+'Z':from), end = Date.parse(clock==='machine'?to+'Z':to)
  const validDates = Number.isFinite(start)&&Number.isFinite(end)
    && (clock==='machine' ? new Date(start).toISOString().slice(0,16)===from && new Date(end).toISOString().slice(0,16)===to
                          : dateInput(new Date(start))===from && dateInput(new Date(end))===to)
  const timeError = !validDates ? 'Enter valid start and end dates.'
    : end<=start ? 'The end time must be after the start time.' : null
  const fieldError = fields.length===0 ? 'Select at least one column above.' : null
  const valid = !timeError && !fieldError
  const range = () => clock==='machine' ? {clock,machineFrom:from+':00',machineTo:to+':00',columns:fields}
    : {clock,from:new Date(start).toISOString(),to:new Date(end).toISOString(),columns:fields}
  const suggestedEnd = typeof latestTime==='string' ? Date.parse(latestTime.slice(0,19)+'Z') : NaN
  const useLatest = () => {
    const until = Math.floor(suggestedEnd/60000)*60000+60000
    setFrom(new Date(until-24*60*60000).toISOString().slice(0,16))
    setTo(new Date(until).toISOString().slice(0,16))
  }
  const openSqlReport = () => {
    const params = new URLSearchParams({
      connection:plan.source.connection, database:plan.source.database,
      table:plan.source.schema+'.'+plan.source.table, timeColumn:plan.source.timestamp,
    })
    if (clock==='machine' && !timeError) {
      params.set('from',from)
      params.set('to',to)
    }
    navigate('/reports?'+params.toString())
  }
  const previewKey = JSON.stringify([plan.id,clock,from,to,fields])
  const preview = useMutation({mutationFn:async ()=>({key:previewKey, result:await api.post<{columns:{title:string}[];rows:unknown[][];invalidMachineTimestampsInArchive?:number|null}>(root+'/'+plan.id+'/preview',{...range(),format:'xlsx'})})})
  const visible = preview.data?.key===previewKey ? preview.data.result : null
  const exportRows = useMutation({mutationFn:(format:'pdf'|'xlsx')=>download(root+'/'+plan.id+'/export',{
    format,...range()})})
  return <Card withBorder><Stack gap="sm">
    <Text fw={600}>Report for this machine</Text>
    <Group>
      <SegmentedControl aria-label="Report time basis" data={[{label:'Machine time',value:'machine'},{label:'Archived time',value:'archive'}]} value={clock}
        onChange={value=>{setClock(value);preview.reset();exportRows.reset()}}/>
      {clock==='machine' && Number.isFinite(suggestedEnd) && <Button variant="subtle" size="xs" onClick={useLatest}>Use last machine day</Button>}
    </Group>
    <Text size="sm" c="dimmed">This report reads the local archive only, even if SQL Server is offline. {clock==='machine'
      ? 'Use the date and time displayed by the machine. The original clock is not converted.'
      : 'Filter by when PlantReport stored the rows. Input uses your local time; exports show archived UTC.'} End time is exclusive.</Text>
    <SimpleGrid cols={{base:1,sm:2}}>
      <TextInput type="datetime-local" label={clock==='machine'?'Machine from':'Archived from'} value={from} onChange={e=>setFrom(e.currentTarget.value)}/>
      <TextInput type="datetime-local" label={clock==='machine'?'Machine until':'Archived until'} value={to} onChange={e=>setTo(e.currentTarget.value)}/>
    </SimpleGrid>
    {(timeError || fieldError) && <Alert color="yellow">{timeError || fieldError}</Alert>}
    <Group>
      <Button variant="light" disabled={!valid||preview.isPending} onClick={()=>preview.mutate()}>Preview</Button>
      <Button disabled={!valid||fields.length>12||license?.readOnly||exportRows.isPending} onClick={()=>exportRows.mutate('pdf')}>PDF</Button>
      <Button variant="outline" disabled={!valid||license?.readOnly||exportRows.isPending} onClick={()=>exportRows.mutate('xlsx')}>Excel</Button>
    </Group>
    {license?.readOnly && <Text size="xs" c="dimmed">Preview is available, but exports are disabled in read-only mode.</Text>}
    {fields.length>12 && <Text size="xs" c="dimmed">Select 12 or fewer source columns for PDF, or use Excel.</Text>}
    <Text size="xs" c="dimmed">If an export has too many records, narrow the period. Preview shows up to 50 matching rows.</Text>
    {preview.error && <Alert color="red">{preview.error.message}</Alert>}
    {visible?.invalidMachineTimestampsInArchive ? <Alert color="yellow">{visible.invalidMachineTimestampsInArchive} rows in this archive lack a valid machine timestamp. Use Archived time to include those rows.</Alert> : null}
    {visible && (visible.rows.length ? <>
      <Text size="xs" c="dimmed">First {visible.rows.length} matching archived rows</Text>
      <ArchiveGrid key={previewKey} rows={visible.rows.map((values,i)=>({id:i,observed:local(String(values[0])),values:values.slice(1).map(show)}))} columns={visible.columns.slice(1).map(c=>c.title)} />
    </> : <Text size="sm">No local archive rows match this period. The original SQL table may still contain records for these dates.</Text>)}
    {user.role==='Admin' && <Group gap="xs">
      <Button variant="subtle" size="xs" onClick={openSqlReport}>Open source SQL report</Button>
      <Text size="xs" c="dimmed">Use this for older records that were not collected into the archive. Requires a SQL connection.</Text>
    </Group>}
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
      if (Array.isArray(saved) && saved.length>0 && saved.every((name):name is string=>typeof name==='string'&&plan.fields.some(f=>f.name===name)))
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
    <MultiSelect label="Show and export these columns" placeholder="Choose columns to display and export" searchable data={plan.fields.map(f=>f.name)} value={selected}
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
    {view==='live' && eventTable && <Alert color="blue">Event log · each row is an alarm or audit event. This is not a continuous machine reading.</Alert>}
    {view==='live' && !eventTable && (parameters.length===0 ? <Alert color="blue">Select columns above to display their readings.</Alert> :
    <div className="sensor-grid">
      {parameters.map(({f,i})=><article key={f.name}>
        <div className="scale"><strong>{f.name}</strong><span>{f.type}</span></div>
        <div className="reading">{show(currentValues?.[i])}</div>
        {f.kind==='number' && f.name!==plan.cursor && <Trend rows={rows} time={time} column={i} name={f.name}/>}
      </article>)}
    </div>)}
    {view==='live'&&!eventTable&&<Text size="xs" c="dimmed">Automatic parameter suggestions use SQL types and names; confirm engineering meaning and units at commissioning. Charts use archived source times, which may lag the live snapshot during backfill. Gaps longer than 2.5 seconds are left open. A read every second does not create missing source records.</Text>}
    {(view==='history'||(view==='live'&&eventTable)) && <ArchiveGrid key={before??0} rows={rows.map(r=>({ id:r.id, observed:local(r.observed), values:selected.map(name=>show(r.values[plan.fields.findIndex(f=>f.name===name)])) }))} columns={selected} />}
    <ArchiveExport plan={plan} fields={selected} latestTime={currentValues?.[time]}/>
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
