import { Badge, Button, Card, Group, Modal, PasswordInput, Select, Stack, Switch, Table, Text, TextInput, Title } from '@mantine/core'
import { IconPlus } from '@tabler/icons-react'
import { useCallback, useEffect, useState } from 'react'
import { api, formatUtc, type Role, type User } from '../api'
import { notifyError, notifyOk } from '../notify'
import { useSession } from '../session'

type Editing = { mode: 'new' } | { mode: 'edit'; user: User } | null

export default function UsersPage() {
  const { user: me, license } = useSession()
  const [users, setUsers] = useState<User[]>([])
  const [editing, setEditing] = useState<Editing>(null)
  const [form, setForm] = useState({ userName: '', displayName: '', role: 'Viewer' as Role, password: '', isDisabled: false })
  const [busy, setBusy] = useState(false)

  const load = useCallback(() => api.get<User[]>('/api/users').then(setUsers).catch(notifyError), [])
  useEffect(() => {
    load()
  }, [load])

  const openNew = () => {
    setForm({ userName: '', displayName: '', role: 'Viewer', password: '', isDisabled: false })
    setEditing({ mode: 'new' })
  }
  const openEdit = (u: User) => {
    setForm({ userName: u.userName, displayName: u.displayName, role: u.role, password: '', isDisabled: u.isDisabled })
    setEditing({ mode: 'edit', user: u })
  }

  const save = async () => {
    if (!editing) return
    setBusy(true)
    try {
      if (editing.mode === 'new') {
        await api.post('/api/users', { userName: form.userName, displayName: form.displayName, role: form.role, password: form.password })
        notifyOk(`User ${form.userName} created.`)
      } else {
        await api.put(`/api/users/${editing.user.id}`, { displayName: form.displayName, role: form.role, isDisabled: form.isDisabled })
        if (form.password) await api.post(`/api/users/${editing.user.id}/password`, { password: form.password })
        notifyOk(`User ${form.userName} updated.`)
      }
      setEditing(null)
      await load()
    } catch (e) {
      notifyError(e)
    } finally {
      setBusy(false)
    }
  }

  const readOnly = license?.readOnly ?? false
  return (
    <Stack>
      <Group justify="space-between">
        <Title order={2}>Users</Title>
        <Button leftSection={<IconPlus size={16} />} onClick={openNew} disabled={readOnly}>
          Add user
        </Button>
      </Group>
      <Card withBorder p={0}>
        <Table striped highlightOnHover>
          <Table.Thead>
            <Table.Tr>
              <Table.Th>User name</Table.Th>
              <Table.Th>Display name</Table.Th>
              <Table.Th>Role</Table.Th>
              <Table.Th>Status</Table.Th>
              <Table.Th>Last sign-in</Table.Th>
              <Table.Th />
            </Table.Tr>
          </Table.Thead>
          <Table.Tbody>
            {users.map((u) => (
              <Table.Tr key={u.id}>
                <Table.Td>{u.userName}</Table.Td>
                <Table.Td>{u.displayName}</Table.Td>
                <Table.Td>
                  <Badge variant="light" color={u.role === 'Admin' ? 'grape' : 'blue'}>
                    {u.role}
                  </Badge>
                </Table.Td>
                <Table.Td>
                  {u.isDisabled ? (
                    <Badge color="gray">Disabled</Badge>
                  ) : u.isLockedOut ? (
                    <Badge color="red">Locked out</Badge>
                  ) : (
                    <Badge color="green">Active</Badge>
                  )}
                </Table.Td>
                <Table.Td>{formatUtc(u.lastLoginUtc)}</Table.Td>
                <Table.Td>
                  <Button size="xs" variant="subtle" onClick={() => openEdit(u)} disabled={readOnly}>
                    Edit
                  </Button>
                </Table.Td>
              </Table.Tr>
            ))}
          </Table.Tbody>
        </Table>
      </Card>
      <Text size="xs" c="dimmed">
        License allows up to {license?.maxUsers ?? '-'} active users.
      </Text>

      <Modal opened={editing !== null} onClose={() => setEditing(null)} title={editing?.mode === 'new' ? 'Add user' : 'Edit user'}>
        <Stack>
          <TextInput
            label="User name"
            value={form.userName}
            disabled={editing?.mode === 'edit'}
            onChange={(e) => setForm({ ...form, userName: e.currentTarget.value })}
          />
          <TextInput label="Display name" value={form.displayName} onChange={(e) => setForm({ ...form, displayName: e.currentTarget.value })} />
          <Select
            label="Role"
            data={[
              { value: 'Viewer', label: 'Viewer - run and export reports' },
              { value: 'Admin', label: 'Admin - full access' },
            ]}
            value={form.role}
            onChange={(v) => setForm({ ...form, role: (v as Role) ?? 'Viewer' })}
            allowDeselect={false}
          />
          <PasswordInput
            label={editing?.mode === 'new' ? 'Password' : 'Reset password'}
            description={editing?.mode === 'new' ? 'At least 8 characters' : 'Leave empty to keep the current password'}
            value={form.password}
            onChange={(e) => setForm({ ...form, password: e.currentTarget.value })}
          />
          {editing?.mode === 'edit' && (
            <Switch
              label="Disabled"
              checked={form.isDisabled}
              disabled={editing.user.id === me.id}
              onChange={(e) => setForm({ ...form, isDisabled: e.currentTarget.checked })}
            />
          )}
          <Button onClick={save} loading={busy}>
            Save
          </Button>
        </Stack>
      </Modal>
    </Stack>
  )
}
