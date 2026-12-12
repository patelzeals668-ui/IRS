import { Alert, Button, Card, Group, NumberInput, PasswordInput, Select, SegmentedControl, Stack, Switch, Text, TextInput, Title } from '@mantine/core'
import { useEffect, useState } from 'react'
import { api, type ConnectionTestResult, type ExplorerConnection, type SourceSettings } from '../api'
import { notifyError, notifyOk } from '../notify'
import { useSession } from '../session'

interface SourceResponse {
  configured: boolean
  settings: SourceSettings | null
  hasPassword: boolean
  serviceAccount: string
}

const defaults: SourceSettings = {
  server: 'localhost',
  authMode: 'Windows',
  userName: '',
  password: '',
  encrypt: true,
  trustServerCertificate: false,
  commandTimeoutSeconds: 60,
}

export default function SettingsPage() {
  const { siteName, refreshSite, license } = useSession()
  const [sources, setSources] = useState<ExplorerConnection[]>([])
  const [selected, setSelected] = useState<string | null>(null)
  const [site, setSite] = useState(siteName)
  const [src, setSrc] = useState<SourceSettings>(defaults)
  const [meta, setMeta] = useState<SourceResponse | null>(null)
  const [test, setTest] = useState<ConnectionTestResult | null>(null)
  const [busy, setBusy] = useState<string | null>(null)
  const readOnly = license?.readOnly ?? false

  const loadSources = () => api.get<ExplorerConnection[]>('/api/explorer/connections')
    .then((items) => setSources(items.filter((source) => source.owned)))

  useEffect(() => {
    loadSources().catch(notifyError)
    api
      .get<SourceResponse>('/api/source')
      .then((r) => {
        setMeta(r)
        if (r.settings) setSrc({ ...r.settings, userName: r.settings.userName ?? '', password: '' })
      })
      .catch(notifyError)
  }, [])

  const act = async (name: string, fn: () => Promise<void>) => {
    setBusy(name)
    try {
      await fn()
    } catch (e) {
      notifyError(e)
    } finally {
      setBusy(null)
    }
  }

  const saveSite = () =>
    act('site', async () => {
      await api.put('/api/settings/site', { siteName: site })
      await refreshSite()
      notifyOk('Site name saved.')
    })

  const testSource = () => act('test', async () => setTest(await api.post<ConnectionTestResult>('/api/source/test', src)))

  const saveSource = () =>
    act('save', async () => {
      setTest(await api.put<ConnectionTestResult>('/api/source', src))
      setMeta((m) => (m ? { ...m, configured: true, hasPassword: m.hasPassword || !!src.password } : m))
      setSrc({ ...src, password: '' })
      notifyOk('Connection saved.')
    })

  const selectedSource = sources.find((source) => source.id === selected)

  return (
    <Stack maw={720}>
      <Title order={2}>Settings</Title>
      <Card withBorder>
        <Stack>
          <Title order={4}>Site</Title>
          <Group align="end">
            <TextInput label="Site / plant name (shown on reports)" value={site} onChange={(e) => setSite(e.currentTarget.value)} style={{ flex: 1 }} />
            <Button onClick={saveSite} loading={busy === 'site'} disabled={readOnly}>
              Save
            </Button>
          </Group>
        </Stack>
      </Card>
      <Card withBorder>
        <Stack>
          <Title order={4}>Shared reporting sources</Title>
          <Text size="sm">Share one of your saved Data Explorer connections with all signed-in PlantReport users.</Text>
          <Select label="Saved connection" value={selected} onChange={setSelected}
            data={sources.map((source) => ({ value: source.id, label: source.name }))} />
          {selectedSource && (
              <Switch label="Share with all signed-in users" checked={selectedSource.shared} disabled={readOnly || busy !== null}
                onChange={(event) => {
                  const share = event.currentTarget.checked
                  void act('sharing', async () => {
                    await api.put(`/api/explorer/connections/${selectedSource.id}/sharing?shared=${share}`, {})
                    await loadSources()
                  })
                }} />
          )}
        </Stack>
      </Card>
      <Card withBorder>
        <Stack>
          <Title order={4}>Site-wide SQL Server connection</Title>
          <Text size="sm" c="dimmed">
            PlantReport only reads from the data collector databases. Use a login with read-only access (db_datareader). With Windows
            authentication, grant access to the service account <b>{meta?.serviceAccount}</b>.
          </Text>
          <TextInput label="Server" placeholder="localhost\SQLEXPRESS" value={src.server} onChange={(e) => setSrc({ ...src, server: e.currentTarget.value })} />
          <SegmentedControl
            data={[
              { value: 'Windows', label: 'Windows authentication' },
              { value: 'Sql', label: 'SQL Server login' },
            ]}
            value={src.authMode}
            onChange={(v) => setSrc({ ...src, authMode: v as SourceSettings['authMode'] })}
          />
          {src.authMode === 'Sql' && (
            <Group grow>
              <TextInput label="Login" value={src.userName ?? ''} onChange={(e) => setSrc({ ...src, userName: e.currentTarget.value })} />
              <PasswordInput
                label="Password"
                placeholder={meta?.hasPassword ? '(unchanged)' : ''}
                value={src.password ?? ''}
                onChange={(e) => setSrc({ ...src, password: e.currentTarget.value })}
              />
            </Group>
          )}
          <Group>
            <Switch label="Encrypt connection" checked={src.encrypt} onChange={(e) => setSrc({ ...src, encrypt: e.currentTarget.checked })} />
            <Switch
              label="Trust server certificate"
              checked={src.trustServerCertificate}
              onChange={(e) => setSrc({ ...src, trustServerCertificate: e.currentTarget.checked })}
            />
            <NumberInput
              label="Query timeout (s)"
              min={5}
              max={600}
              w={140}
              value={src.commandTimeoutSeconds}
              onChange={(v) => setSrc({ ...src, commandTimeoutSeconds: Number(v) || 60 })}
            />
          </Group>
          {test && (
            <Alert color={test.success ? (test.writePermissions.length ? 'yellow' : 'green') : 'red'} title={test.message}>
              {test.success && (
                <>
                  <Text size="sm">
                    SQL Server {test.serverVersion}, signed in as {test.loginName}.
                  </Text>
                  {test.writePermissions.length > 0 && (
                    <Text size="sm" mt={4}>
                      Warning: this login has more rights than needed ({test.writePermissions.join(', ')}). A read-only login is recommended.
                    </Text>
                  )}
                </>
              )}
            </Alert>
          )}
          <Group justify="end">
            <Button variant="default" onClick={testSource} loading={busy === 'test'}>
              Test connection
            </Button>
            <Button onClick={saveSource} loading={busy === 'save'} disabled={readOnly}>
              Save
            </Button>
          </Group>
        </Stack>
      </Card>
    </Stack>
  )
}
