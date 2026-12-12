import { Badge, Button, Card, CopyButton, Group, Stack, Table, Text, Textarea, Title } from '@mantine/core'
import { useState } from 'react'
import { api } from '../api'
import { notifyError, notifyOk } from '../notify'
import { useSession } from '../session'

export default function LicensePage() {
  const { license, refreshLicense, user } = useSession()
  const [key, setKey] = useState('')
  const [busy, setBusy] = useState(false)

  const install = async () => {
    setBusy(true)
    try {
      await api.post('/api/license', { licenseKey: key.trim() })
      await refreshLicense()
      setKey('')
      notifyOk('License installed.')
    } catch (e) {
      notifyError(e)
    } finally {
      setBusy(false)
    }
  }

  if (!license) return null
  const color = license.mode === 'Licensed' ? 'green' : license.readOnly ? 'red' : 'yellow'
  const rows: [string, string][] = [
    ['Status', license.message],
    ['Trial started', license.trialStartedUtc ? new Date(license.trialStartedUtc).toLocaleString() : '—'],
    ['Edition', license.edition ?? '-'],
    ['Licensed to', license.customer ?? '-'],
    ['License ID', license.licenseId ?? '-'],
    ['Maximum users', String(license.maxUsers)],
    ['Expires', license.expiresUtc ? new Date(license.expiresUtc).toLocaleString() : license.readOnly ? 'Unavailable' : 'Never'],
  ]

  return (
    <Stack maw={720}>
      <Group>
        <Title order={2}>License</Title>
        <Badge color={color} size="lg" variant="light">
          {license.mode}
        </Badge>
      </Group>
      <Card withBorder>
        <Table>
          <Table.Tbody>
            {rows.map(([k, v]) => (
              <Table.Tr key={k}>
                <Table.Td w={180} fw={500}>
                  {k}
                </Table.Td>
                <Table.Td>{v}</Table.Td>
              </Table.Tr>
            ))}
            <Table.Tr>
              <Table.Td fw={500}>Machine code</Table.Td>
              <Table.Td>
                <Group gap="xs">
                  <Text ff="monospace" data-testid="machine-code">
                    {license.machineCode}
                  </Text>
                  <CopyButton value={license.machineCode}>
                    {({ copied, copy }) => (
                      <Button size="compact-xs" variant="subtle" onClick={copy}>
                        {copied ? 'Copied' : 'Copy'}
                      </Button>
                    )}
                  </CopyButton>
                </Group>
              </Table.Td>
            </Table.Tr>
          </Table.Tbody>
        </Table>
      </Card>
      {user.role === 'Admin' && (
        <Card withBorder>
          <Stack>
            <Title order={4}>Install license key</Title>
            <Text size="sm" c="dimmed">
              Send the machine code above to your supplier to receive a license key, then paste it here.
            </Text>
            <Textarea autosize minRows={3} ff="monospace" value={key} onChange={(e) => setKey(e.currentTarget.value)} placeholder="Paste license key" />
            <Group justify="end">
              <Button onClick={install} loading={busy} disabled={!key.trim()}>
                Install
              </Button>
            </Group>
          </Stack>
        </Card>
      )}
    </Stack>
  )
}
