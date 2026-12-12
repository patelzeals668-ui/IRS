import { Alert, Button, PasswordInput, Stack, TextInput } from '@mantine/core'
import { useState, type FormEvent } from 'react'
import { api } from '../api'
import AuthCard from './AuthCard'

export default function SetupPage({ isLocal, onDone }: { isLocal: boolean; onDone: () => Promise<void> }) {
  const [form, setForm] = useState({ siteName: '', userName: '', displayName: '', password: '', confirm: '' })
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const set = (k: keyof typeof form) => (e: { currentTarget: { value: string } }) =>
    setForm({ ...form, [k]: e.currentTarget.value })

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (!form.userName.trim()) return setError('Enter your sign-in username.')
    if (form.password !== form.confirm) return setError('Passwords do not match.')
    setBusy(true)
    setError(null)
    try {
      await api.post('/api/setup', form)
      await onDone()
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <AuthCard title="Welcome" subtitle="Create the first administrator account to finish setting up PlantReport.">
      {!isLocal ? (
        <Alert color="yellow">For security, first-time setup must be done in a browser on the server itself (http://localhost:5080).</Alert>
      ) : (
        <form onSubmit={submit}>
          <Stack>
            {error && <Alert color="red">{error}</Alert>}
            <TextInput label="Site / plant name" description="Shown beside PlantReport. This is not a login." placeholder="e.g. Plant 1 - Packaging" value={form.siteName} onChange={set('siteName')} />
            <TextInput label="Sign-in username" autoComplete="username" description="Use this name each time you sign in." value={form.userName} onChange={set('userName')} required />
            <TextInput label="Display name (optional)" value={form.displayName} onChange={set('displayName')} />
            <PasswordInput label="Password" description="At least 8 characters" value={form.password} onChange={set('password')} required />
            <PasswordInput label="Confirm password" value={form.confirm} onChange={set('confirm')} required />
            <Button type="submit" loading={busy}>
              Create account{form.userName.trim() && " for " + form.userName.trim()}
            </Button>
          </Stack>
        </form>
      )}
    </AuthCard>
  )
}
