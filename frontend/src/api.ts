import { rsaOaepEncrypt } from './rsaOaep'

export class ApiError extends Error {
  status: number
  constructor(status: number, message: string) {
    super(message)
    this.status = status
  }
}

async function errorFrom(res: Response): Promise<ApiError> {
  let message = `${res.status} ${res.statusText}`
  try {
    const body = await res.json()
    message = body.detail || body.title || message
  } catch {
    /* not JSON */
  }
  return new ApiError(res.status, message)
}

async function request<T>(method: string, url: string, body?: unknown): Promise<T> {
  const res = await fetch(url, {
    method,
    signal: AbortSignal.timeout(url.endsWith('/live') ? 90000 : 60000),
    credentials: 'same-origin',
    headers: {
      'X-PlantReport-Request': '1',
      ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}),
    },
    body: body !== undefined ? JSON.stringify(body) : undefined,
  })
  if (res.status === 401 && !url.startsWith('/api/auth/')) window.dispatchEvent(new Event('session-expired'))
  if (!res.ok) throw await errorFrom(res)
  if (res.status === 204) return undefined as T
  const text = await res.text()
  return (text ? JSON.parse(text) : undefined) as T
}

export const api = {
  get: <T>(url: string) => request<T>('GET', url),
  post: <T>(url: string, body?: unknown) => request<T>('POST', url, body ?? {}),
  put: <T>(url: string, body?: unknown) => request<T>('PUT', url, body ?? {}),
  del: <T>(url: string) => request<T>('DELETE', url),
}

export async function download(url: string, body: unknown): Promise<string> {
  const res = await fetch(url, {
    method: 'POST',
    credentials: 'same-origin',
    headers: { 'X-PlantReport-Request': '1', 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  })
  if (!res.ok) throw await errorFrom(res)
  const disposition = res.headers.get('Content-Disposition') ?? ''
  const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(disposition)
  const fileName = match ? decodeURIComponent(match[1]) : 'report'
  const blob = await res.blob()
  const href = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = href
  a.download = fileName
  document.body.appendChild(a)
  a.click()
  a.remove()
  URL.revokeObjectURL(href)
  const desktop = (window as Window & { plantReportDesktop?: boolean }).plantReportDesktop
  return desktop ? `Export prepared: ${fileName}` : `Downloaded ${fileName}`
}

export type Role = 'Admin' | 'Viewer'

export interface User {
  id: number
  userName: string
  displayName: string
  role: Role
  isDisabled: boolean
  isLockedOut: boolean
  lastLoginUtc: string | null
  createdUtc: string
}

export interface LicenseStatus {
  trialStartedUtc?: string | null
  mode: 'Trial' | 'Licensed' | 'Expired'
  readOnly: boolean
  daysRemaining: number | null
  customer: string | null
  edition: string | null
  licenseId: string | null
  maxUsers: number
  expiresUtc: string | null
  machineCode: string
  message: string
}

export interface DatabaseInfo {
  name: string
  looksLikeBdc: boolean
  tables: string[]
}

export interface ColumnInfo {
  name: string
  dataType: string
  isNullable: boolean
  ordinal: number
}

export interface TableInfo {
  schema: string
  name: string
  rowCount: number
  columns: ColumnInfo[]
}

export type ReportKind = 'AuditTrail' | 'Alarms' | 'DataLog'

export interface ReportRequest {
  connectionId?: string
  database: string
  kind: ReportKind
  table?: string | null
  timeColumn?: string | null
  from?: string | null
  to?: string | null
  user?: string | null
  search?: string | null
  page?: number
  pageSize?: number
  ascending?: boolean
}

export interface ReportColumn {
  name: string
  title: string
  type: 'datetime' | 'number' | 'bool' | 'text'
}

export interface ReportResult {
  title: string
  database: string
  table: string
  timeColumn: string | null
  userColumn: string | null
  columns: ReportColumn[]
  rows: unknown[][]
  total: number
  page: number
  pageSize: number
  summary: { title: string; columns: string[]; rows: string[][] } | null
}

export interface SourceSettings {
  server: string
  authMode: 'Windows' | 'Sql'
  userName: string | null
  password: string | null
  encrypt: boolean
  trustServerCertificate: boolean
  commandTimeoutSeconds: number
}

export interface ConnectionTestResult {
  success: boolean
  message: string
  serverVersion: string | null
  loginName: string | null
  writePermissions: string[]
}

export interface AuditEvent {
  id: number
  tsUtc: string
  userName: string
  action: string
  details: string
  clientIp: string | null
  prevHash: string
  hash: string
}

export type AuthMode = 'Windows' | 'Sql'

export interface ExplorerConnection {
  owned: boolean
  shared: boolean
  id: string
  name: string
  host: string
  port: number | null
  database: string | null
  authMode: AuthMode
  userName: string | null
  hasPassword: boolean
  encrypt: boolean
  trustServerCertificate: boolean
  createdUtc: string
  lastUsedUtc: string | null
}

export interface ServerInfo {
  serverVersion: string
  productLevel: string
  edition: string
  loginName: string
  writePermissions: string[]
}

export interface ExplorerConnectResult {
  connection: ExplorerConnection
  server: ServerInfo
}

export interface ExplorerDatabase {
  name: string
  isSystem: boolean
  accessible: boolean
  state: string
  createdUtc: string
}

export interface ExplorerTable {
  schema: string
  name: string
  type: string
  rowCount: number | null
  columnCount: number
}

export type ColumnKind = 'datetime' | 'number' | 'bool' | 'binary' | 'text'

export interface ExplorerColumn {
  name: string
  ordinal: number
  dataType: string
  displayType: string
  isNullable: boolean
  isPrimaryKey: boolean
  maxLength: number | null
  precision: number | null
  scale: number | null
  kind: ColumnKind
}

export interface PreviewResult {
  database: string
  schema: string
  table: string
  columns: { name: string; dataType: string; kind: ColumnKind }[]
  rows: unknown[][]
  limit: number
  totalRows: number | null
  truncated: boolean
  elapsedMs: number
}

/** Encrypts a secret with the server's one-time RSA-OAEP key so the plaintext never appears in network traffic. */
export async function sealSecret(secret: string): Promise<{ keyId: string; cipherText: string }> {
  const key = await api.get<{ keyId: string; publicKey: string; modulus: string; exponent: string; nonce: string }>(
    '/api/explorer/key',
  )
  const payload = new TextEncoder().encode(JSON.stringify({ n: key.nonce, p: secret }))
  if (payload.length > 190) throw new Error('The password is too long.')
  let sealed: Uint8Array
  if (globalThis.crypto?.subtle) {
    const spki = Uint8Array.from(atob(key.publicKey), (c) => c.charCodeAt(0))
    const rsa = await crypto.subtle.importKey('spki', spki, { name: 'RSA-OAEP', hash: 'SHA-256' }, false, ['encrypt'])
    sealed = new Uint8Array(await crypto.subtle.encrypt({ name: 'RSA-OAEP' }, rsa, payload))
  } else {
    sealed = rsaOaepEncrypt(key.modulus, key.exponent, payload)
  }
  let binary = ''
  sealed.forEach((b) => (binary += String.fromCharCode(b)))
  return { keyId: key.keyId, cipherText: btoa(binary) }
}

export function formatCell(value: unknown, type: string): string {
  if (value === null || value === undefined) return ''
  if (type === 'datetime' && typeof value === 'string') return value.replace('T', ' ').substring(0, 19)
  if (type === 'bool') return value ? 'Yes' : 'No'
  return String(value)
}

export function formatUtc(value: string | null): string {
  if (!value) return ''
  return new Date(value).toLocaleString()
}
