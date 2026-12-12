import { Alert, Badge, Button, Card, Group, Select, Stack, Text } from '@mantine/core'
import { useEffect, useState, type ReactNode } from 'react'
import { ApiError, type PreviewResult } from '../../api'

type Frame = { version: string; snapshot: PreviewResult; hasKey: boolean }
type Props = {
  url: string
  selection: string
  times: string[]
  render: (data: PreviewResult) => ReactNode
}

export default function LiveMonitor({ url, selection, times, render }: Props) {
  const [timestamp, setTimestamp] = useState(times[0])
  const [seconds, setSeconds] = useState('1')
  const [running, setRunning] = useState(false)
  const [frame, setFrame] = useState<Frame>()
  const [status, setStatus] = useState('Ready')
  const [received, setReceived] = useState('')
  const [error, setError] = useState('')

  useEffect(() => {
    if (!running) return
    const controller = new AbortController()
    const { signal } = controller
    let retry: ReturnType<typeof setTimeout>
    let failures = 0
    let previous = ''
    let after: string | undefined
    let changed = Date.now()

    async function next() {
      try {
        const response = await fetch(url, {
          method: 'POST', signal, cache: 'no-store',
          headers: { 'Content-Type': 'application/json', 'X-PlantReport-Request': '1' },
          body: JSON.stringify({ ...JSON.parse(selection), timestamp, seconds: Number(seconds), after }),
        })
        if (!response.ok) {
          const problem = await response.json().catch(() => ({}))
          throw new ApiError(response.status, problem.detail || 'Session or connection unavailable.')
        }
        const result: Frame = await response.json()
        if (signal.aborted) return
        after = result.version
        failures = 0
        const rows = JSON.stringify(result.snapshot.rows)
        const updated = previous !== '' && previous !== rows && result.snapshot.rows.length > 0
        if (updated) changed = Date.now()
        const stale = Date.now() - changed >= Math.max(30, 3 * Number(seconds)) * 1000
        setStatus(!result.snapshot.rows.length ? 'Connected · no records' : updated ? 'Snapshot changed' :
          stale ? 'Stale · no change' : previous ? 'Connected · unchanged' : 'Connected · initial snapshot')
        previous = rows
        setFrame(result)
        setReceived(new Date().toLocaleTimeString())
        setError('')
        // The service holds this request until the next shared sample is due.
        retry = setTimeout(next, 0)
      } catch (e) {
        if (signal.aborted) return
        setError(e instanceof Error ? e.message : 'Connection lost')
        if (e instanceof ApiError && e.status < 500) {
          setStatus(e.status === 403 ? 'Permission denied' : 'Disconnected')
          setRunning(false)
          return
        }
        setStatus('Reconnecting · stale')
        retry = setTimeout(next, Math.min(60000, 1000 * 2 ** ++failures))
      }
    }
    void next()
    return () => { controller.abort(); clearTimeout(retry) }
  }, [url, selection, timestamp, seconds, running])

  return <Card withBorder>
    <Stack gap="xs">
      <Group justify="space-between">
        <Text fw={600}>Live monitor · latest 100 records</Text>
        <Badge color={error || status.includes('Stale') ? 'orange' : 'blue'}>{status}</Badge>
      </Group>
      <Group align="end">
        <Select label="Source timestamp" data={times} value={timestamp} disabled={running} allowDeselect={false}
          onChange={v => { if (v) { setTimestamp(v); setFrame(undefined); setReceived(''); setStatus('Ready'); setError('') } }} />
        <Select label="Refresh (seconds)" data={['1','2','5','10','30','60']} value={seconds} disabled={running}
          allowDeselect={false} onChange={v => { if (v) setSeconds(v) }} />
        <Button onClick={() => { setRunning(!running); setStatus(running ? 'Paused' : 'Connecting'); setError('') }}>
          {running ? 'Pause' : 'Start monitoring'}
        </Button>
      </Group>
      <Text size="sm">Snapshot only. Polling does not control source logging or guarantee capture of every row.
        Historical filters and exports below apply only to Data Explorer.</Text>
      {frame && !frame.hasKey && <Alert color="yellow">No primary key. Rows with equal timestamps may change order or fall outside this window.</Alert>}
      {error && <Alert color="orange">{error} {frame && 'Last sample is stale.'}</Alert>}
      {frame && <><Text size="sm">Last successful read · {received}</Text>{render(frame.snapshot)}</>}
    </Stack>
  </Card>
}
