import { Alert, Button, Card, Code, Group, Pagination, ScrollArea, SimpleGrid, Stack, Table, Text, TextInput, Title } from '@mantine/core'
import { IconSearch, IconShieldCheck } from '@tabler/icons-react'
import { useCallback, useEffect, useState } from 'react'
import { api, formatUtc, type AuditEvent } from '../api'
import { notifyError } from '../notify'

const PAGE_SIZE = 50

export default function AuditPage() {
  const [filters, setFilters] = useState({ from: '', to: '', user: '', action: '', search: '' })
  const [page, setPage] = useState(1)
  const [data, setData] = useState<{ rows: AuditEvent[]; total: number } | null>(null)
  const [verify, setVerify] = useState<{ valid: boolean; checked: number; firstBrokenId: number | null } | null>(null)

  const load = useCallback(
    async (p: number) => {
      const q = new URLSearchParams({ page: String(p), pageSize: String(PAGE_SIZE) })
      for (const [k, v] of Object.entries(filters)) if (v) q.set(k, k === 'from' || k === 'to' ? new Date(v).toISOString() : v)
      try {
        setData(await api.get(`/api/audit?${q}`))
        setPage(p)
      } catch (e) {
        notifyError(e)
      }
    },
    [filters],
  )

  useEffect(() => {
    load(1)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  const runVerify = async () => {
    try {
      setVerify(await api.get('/api/audit/verify'))
      await load(page)
    } catch (e) {
      notifyError(e)
    }
  }

  const set = (k: keyof typeof filters) => (e: { currentTarget: { value: string } }) => setFilters({ ...filters, [k]: e.currentTarget.value })

  return (
    <Stack>
      <Group justify="space-between">
        <Title order={2}>Audit trail</Title>
        <Button variant="light" leftSection={<IconShieldCheck size={16} />} onClick={runVerify}>
          Verify integrity
        </Button>
      </Group>
      {verify && (
        <Alert color={verify.valid ? 'green' : 'red'} title={verify.valid ? 'Audit trail intact' : 'Audit trail tampered'}>
          {verify.valid
            ? `All ${verify.checked} events verified against the hash chain.`
            : `The hash chain is broken at event #${verify.firstBrokenId}. Records from this point may have been modified.`}
        </Alert>
      )}
      <Card withBorder>
        <SimpleGrid cols={{ base: 1, sm: 3, md: 6 }}>
          <TextInput type="datetime-local" label="From" value={filters.from} onChange={set('from')} />
          <TextInput type="datetime-local" label="To" value={filters.to} onChange={set('to')} />
          <TextInput label="User" value={filters.user} onChange={set('user')} />
          <TextInput label="Action" placeholder="e.g. Report.Exported" value={filters.action} onChange={set('action')} />
          <TextInput label="Contains" value={filters.search} onChange={set('search')} />
          <Button mt={24} leftSection={<IconSearch size={16} />} onClick={() => load(1)}>
            Search
          </Button>
        </SimpleGrid>
      </Card>
      {data && (
        <Card withBorder>
          <Group justify="space-between" mb="sm">
            <Text size="sm" c="dimmed">
              {data.total.toLocaleString()} event(s)
            </Text>
            {data.total > PAGE_SIZE && <Pagination size="sm" total={Math.ceil(data.total / PAGE_SIZE)} value={page} onChange={load} />}
          </Group>
          <ScrollArea>
            <Table striped fz="sm">
              <Table.Thead>
                <Table.Tr>
                  <Table.Th>#</Table.Th>
                  <Table.Th>Time</Table.Th>
                  <Table.Th>User</Table.Th>
                  <Table.Th>Action</Table.Th>
                  <Table.Th>Details</Table.Th>
                  <Table.Th>Client</Table.Th>
                  <Table.Th>Hash</Table.Th>
                </Table.Tr>
              </Table.Thead>
              <Table.Tbody>
                {data.rows.map((r) => (
                  <Table.Tr key={r.id}>
                    <Table.Td>{r.id}</Table.Td>
                    <Table.Td style={{ whiteSpace: 'nowrap' }}>{formatUtc(r.tsUtc)}</Table.Td>
                    <Table.Td>{r.userName}</Table.Td>
                    <Table.Td>
                      <Code>{r.action}</Code>
                    </Table.Td>
                    <Table.Td>{r.details}</Table.Td>
                    <Table.Td>{r.clientIp}</Table.Td>
                    <Table.Td>
                      <Code title={r.hash}>{r.hash.substring(0, 10)}</Code>
                    </Table.Td>
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
          </ScrollArea>
        </Card>
      )}
    </Stack>
  )
}
