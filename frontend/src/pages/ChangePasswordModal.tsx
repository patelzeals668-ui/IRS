import { Button, Modal, PasswordInput, Stack } from '@mantine/core'
import { useState } from 'react'
import { api } from '../api'
import { notifyError, notifyOk } from '../notify'

export default function ChangePasswordModal({ opened, onClose }: { opened: boolean; onClose: () => void }) {
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const [busy, setBusy] = useState(false)

  const save = async () => {
    setBusy(true)
    try {
      await api.post('/api/auth/password', { currentPassword: current, newPassword: next })
      notifyOk('Password changed.')
      setCurrent('')
      setNext('')
      onClose()
    } catch (e) {
      notifyError(e)
    } finally {
      setBusy(false)
    }
  }

  return (
    <Modal opened={opened} onClose={onClose} title="Change password">
      <Stack>
        <PasswordInput label="Current password" value={current} onChange={(e) => setCurrent(e.currentTarget.value)} />
        <PasswordInput label="New password" description="At least 8 characters" value={next} onChange={(e) => setNext(e.currentTarget.value)} />
        <Button onClick={save} loading={busy} disabled={!current || !next}>
          Save
        </Button>
      </Stack>
    </Modal>
  )
}
