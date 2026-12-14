import { useQueryClient } from '@tanstack/react-query'
import Dashboard from './pages/Dashboard'
import { Alert, Button, Center, Loader, Stack } from '@mantine/core'
import { useCallback, useEffect, useState } from 'react'
import { Navigate, Route, Routes } from 'react-router-dom'
import { ApiError, api, type LicenseStatus, type User } from './api'
import Layout from './Layout'
import AuditPage from './pages/AuditPage'
import ExplorerPage from './pages/ExplorerPage'
import LicensePage from './pages/LicensePage'
import LoginPage from './pages/LoginPage'
import ReportsPage from './pages/ReportsPage'
import SettingsPage from './pages/SettingsPage'
import SetupPage from './pages/SetupPage'
import UsersPage from './pages/UsersPage'
import { SessionContext } from './session'

type Boot = { state: 'offline' } | { state: 'loading' } | { state: 'setup'; isLocal: boolean } | { state: 'login' } | { state: 'ready'; user: User }

export default function App() {
  const cache = useQueryClient()
  const [boot, setBoot] = useState<Boot>({ state: 'loading' })
  const [license, setLicense] = useState<LicenseStatus | null>(null)
  const [siteName, setSiteName] = useState('')

  const refreshLicense = useCallback(async () => setLicense(await api.get<LicenseStatus>('/api/license')), [])
  const refreshSite = useCallback(
    async () => setSiteName((await api.get<{ siteName: string }>('/api/settings/site')).siteName),
    [],
  )

  const load = useCallback(async () => {
    const setup = await api.get<{ needsSetup: boolean; isLocal: boolean }>('/api/setup/status')
    if (setup.needsSetup) return setBoot({ state: 'setup', isLocal: setup.isLocal })
    try {
      const user = await api.get<User>('/api/auth/me')
      await Promise.all([refreshLicense(), refreshSite()])
      setBoot({ state: 'ready', user })
    } catch (e) {
      if (e instanceof ApiError && e.status === 401) setBoot({ state: 'login' })
      else throw e
    }
  }, [refreshLicense, refreshSite])

  useEffect(() => {
    void Promise.resolve().then(load).catch(() => setBoot({ state: 'offline' }))
  }, [load])

  useEffect(() => {
    const expired = () => { cache.clear(); setBoot({state:'login'}) }
    window.addEventListener('session-expired', expired)
    return () => window.removeEventListener('session-expired', expired)
  }, [cache])

  const logout = useCallback(async () => {
    await api.post('/api/auth/logout')
    cache.clear()
    setBoot({ state: 'login' })
  }, [cache])

  if (boot.state === 'offline') return <Center h="100%"><Stack>
    <Alert color="orange" title="PlantReport service unavailable">Check the Windows service and retry. Your saved reports are unchanged.</Alert>
    <Button onClick={() => { setBoot({state:'loading'}); void load().catch(() => setBoot({state:'offline'})) }}>Retry connection</Button>
  </Stack></Center>
  if (boot.state === 'loading')
    return (
      <Center h="100%">
        <Loader />
      </Center>
    )
  if (boot.state === 'setup') return <SetupPage isLocal={boot.isLocal} onDone={load} />
  if (boot.state === 'login') return <LoginPage onDone={load} />

  const isAdmin = boot.user.role === 'Admin'
  return (
    <SessionContext.Provider value={{ user: boot.user, license, siteName, refreshLicense, refreshSite, logout }}>
      <Routes>
        <Route element={<Layout />}>
          <Route path="/" element={<Navigate to={isAdmin ? "/reports" : "/dashboard"} replace />} />
          <Route path="/dashboard" element={<Dashboard />} />
          <Route path="/reports" element={isAdmin ? <ReportsPage /> : <Navigate to="/dashboard" replace />} />
          <Route path="/explorer" element={isAdmin ? <ExplorerPage /> : <Navigate to="/dashboard" replace />} />
          <Route path="/license" element={<LicensePage />} />
          {isAdmin && <Route path="/users" element={<UsersPage />} />}
          {isAdmin && <Route path="/audit" element={<AuditPage />} />}
          {isAdmin && <Route path="/settings" element={<SettingsPage />} />}
          <Route path="*" element={<Navigate to={isAdmin ? "/reports" : "/dashboard"} replace />} />
        </Route>
      </Routes>
    </SessionContext.Provider>
  )
}
