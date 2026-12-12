import { Alert, Button, Group, NumberInput, PasswordInput, SegmentedControl, SimpleGrid, Stack, Switch, Text, TextInput, Tooltip } from '@mantine/core'
import { IconLock, IconPlugConnected } from '@tabler/icons-react'
import { useMutation } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { api, sealSecret, type AuthMode, type ExplorerConnection, type ExplorerConnectResult } from '../../api'

interface Props {
  existing?: ExplorerConnection
  isAdmin: boolean
  onConnected: (result: ExplorerConnectResult) => void
  onCancel?: () => void
}

export default function ConnectionForm({ existing, isAdmin, onConnected, onCancel }: Props) {
  const [host, setHost] = useState(existing?.host ?? '')
  const [port, setPort] = useState<number | string>(existing ? existing.port ?? '' : 1433)
  const [database, setDatabase] = useState(existing?.database ?? '')
  const [authMode, setAuthMode] = useState<AuthMode>(existing?.authMode ?? 'Sql')
  const [userName, setUserName] = useState(existing?.userName ?? '')
  const [password, setPassword] = useState('')
  const [name, setName] = useState(existing?.name ?? '')
  const [encrypt, setEncrypt] = useState(existing?.encrypt ?? true)
  const [trustCert, setTrustCert] = useState(existing?.trustServerCertificate ?? true)

  const connect = useMutation({
    mutationFn: async () => {
      const sealed = authMode === 'Sql' && password ? await sealSecret(password) : null
      const payload = {
        host: host.trim(),
        port: typeof port === 'number' ? port : null,
        database: database.trim() || null,
        authMode,
        userName: authMode === 'Sql' ? userName.trim() : null,
        encryptedPassword: sealed?.cipherText ?? null,
        keyId: sealed?.keyId ?? null,
        encrypt,
        trustServerCertificate: trustCert,
        name: name.trim() || null,
      }
      const base = '/api/explorer/connections'
      return existing ? api.put<ExplorerConnectResult>(`${base}/${existing.id}`, payload) : api.post<ExplorerConnectResult>(base, payload)
    },
    onSuccess: (result) => {
      setPassword('')
      onConnected(result)
    },
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    connect.mutate()
  }

  const canSubmit = host.trim() !== '' && (authMode === 'Windows' || (userName.trim() !== '' && (password !== '' || !!existing?.hasPassword)))

  return (
    <form onSubmit={submit} data-testid="connection-form">
      <Stack>
        <SimpleGrid cols={{ base: 1, sm: 3 }}>
          <TextInput
            label="Host / IP"
            placeholder="sql01.plant.local or 10.0.0.5\SQLEXPRESS"
            required
            value={host}
            onChange={(e) => setHost(e.currentTarget.value)}
            style={{ gridColumn: 'span 2' }}
            data-autofocus
            name="host"
          />
          <NumberInput label="Port" placeholder="Default" min={1} max={65535} value={port} onChange={setPort} allowDecimal={false} name="port" />
        </SimpleGrid>
        <TextInput
          label="Database (optional)"
          description="Initial database. Leave empty to list every database you can access."
          value={database}
          onChange={(e) => setDatabase(e.currentTarget.value)}
          name="database"
        />
        <div>
          <Text size="sm" fw={500} mb={4}>
            Authentication
          </Text>
          <SegmentedControl
            fullWidth
            value={authMode}
            onChange={(v) => setAuthMode(v as AuthMode)}
            data={[
              { value: 'Sql', label: 'SQL Server authentication' },
              {
                value: 'Windows',
                disabled: !isAdmin,
                label: (
                  <Tooltip label="Connects as the PlantReport service account; administrators only" disabled={isAdmin}>
                    <span>Windows authentication</span>
                  </Tooltip>
                ),
              },
            ]}
          />
        </div>
        {authMode === 'Sql' ? (
          <SimpleGrid cols={{ base: 1, sm: 2 }}>
            <TextInput label="Username" required autoComplete="username" value={userName} onChange={(e) => setUserName(e.currentTarget.value)} name="username" />
            <PasswordInput
              label="Password"
              required={!existing?.hasPassword}
              description={existing?.hasPassword ? "Leave blank to keep the current password for the same server and login." : undefined}
              autoComplete="current-password"
              value={password}
              onChange={(e) => setPassword(e.currentTarget.value)}
              name="password"
            />
          </SimpleGrid>
        ) : (
          <Text size="sm" c="dimmed">
            The connection uses the Windows account the PlantReport service runs as.
          </Text>
        )}
        <TextInput label="Connection name (optional)" placeholder="e.g. Line 3 historian" value={name} onChange={(e) => setName(e.currentTarget.value)} />
        <Group>
          <Switch label="Encrypt connection" checked={encrypt} onChange={(e) => setEncrypt(e.currentTarget.checked)} />
          <Switch label="Trust server certificate" checked={trustCert} onChange={(e) => setTrustCert(e.currentTarget.checked)} />
        </Group>
        {connect.error && (
          <Alert color="red" title="Connection failed" data-testid="connection-error">
            {connect.error.message}
          </Alert>
        )}
        <Group justify="space-between">
          <Group gap={6}>
            <IconLock size={14} color="var(--mantine-color-dimmed)" />
            <Text size="xs" c="dimmed">
              The password is encrypted in your browser before it is sent and stored encrypted (AES-256). It is never shown again.
            </Text>
          </Group>
          <Group>
            {onCancel && (
              <Button variant="default" onClick={onCancel}>
                Cancel
              </Button>
            )}
            <Button type="submit" leftSection={<IconPlugConnected size={16} />} loading={connect.isPending} disabled={!canSubmit}>
              {existing ? "Save connection" : "Connect"}
            </Button>
          </Group>
        </Group>
      </Stack>
    </form>
  )
}
