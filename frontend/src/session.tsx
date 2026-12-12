import { createContext, useContext } from 'react'
import type { LicenseStatus, User } from './api'

export interface Session {
  user: User
  license: LicenseStatus | null
  siteName: string
  refreshLicense: () => Promise<void>
  refreshSite: () => Promise<void>
  logout: () => Promise<void>
}

export const SessionContext = createContext<Session | null>(null)

export function useSession(): Session {
  const s = useContext(SessionContext)
  if (!s) throw new Error('No session')
  return s
}
