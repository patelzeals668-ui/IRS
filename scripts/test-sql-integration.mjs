import assert from 'node:assert/strict'
import { constants, createHash, createPublicKey, publicEncrypt } from 'node:crypto'
import { mkdir, writeFile } from 'node:fs/promises'
import { join } from 'node:path'

const mode = process.argv[2] ?? 'verify'
const base = new URL(process.env.PLANTREPORT_TEST_URL ?? 'http://127.0.0.1:16080')
const output = process.env.PLANTREPORT_TEST_OUTPUT ?? 'artifacts/sql-acceptance'
const sqlPassword = process.env.PLANTREPORT_TEST_SQL_PASSWORD
assert.ok(sqlPassword, 'Set PLANTREPORT_TEST_SQL_PASSWORD to the synthetic reader password.')
assert.equal(base.hostname, '127.0.0.1', 'Use an isolated loopback PlantReport instance.')
const password = 'Integration-' + sqlPassword
const admin = { userName: 'fixture_admin', password }
const viewer = { userName: 'fixture_viewer', password }
const registry = '/api/explorer/connections'
const database = 'CHTQ007'

function session() {
  let cookie = ''
  return async (path, { method = 'GET', value, status = 200, csrf = true } = {}) => {
    const headers = { 'content-type': 'application/json', cookie }
    if (csrf) headers['X-PlantReport-Request'] = '1'
    const response = await fetch(new URL(path, base), {
      method, headers, body: value === undefined ? undefined : JSON.stringify(value),
      signal: AbortSignal.timeout(60_000),
    })
    const received = response.headers.get('set-cookie')
    if (received) cookie = received.split(';')[0]
    assert.equal(response.status, status, `${method} ${path}: ${response.status === status ? '' : await response.text()}`)
    return response
  }
}

const request = session()
const other = session()
const json = async (call, path, options) => (await call(path, options)).json()
const post = (value, status = 200) => ({ method: 'POST', value, status })
const put = (value, status = 204) => ({ method: 'PUT', value, status })

await request('/api/health')
if (mode === 'verify') {
  assert.equal((await json(request, '/api/setup/status')).needsSetup, true, 'Use a fresh isolated application data directory.')
  await request('/api/setup', post({ ...admin, displayName: 'Fixture admin', siteName: 'Synthetic fixture' }))
  await request('/api/auth/logout', post({}, 204))
}
await request('/api/auth/login', post(admin))

if (mode !== 'verify') {
  const sources = await json(request, registry)
  assert.equal(sources[0]?.name, 'Fixture reader updated')
  const response = await request(`/api/databases?connectionId=${sources[0].id}`, { status: mode === 'unavailable' ? 504 : 200 })
  if (mode === 'unavailable') {
    const problem = await response.json()
    assert.ok(problem.traceId)
    assert.ok(!JSON.stringify(problem).includes(sqlPassword))
  } else {
    assert.ok((await response.json()).some((row) => row.name === database))
  }
  console.log(`${mode}: verified`)
  process.exit(0)
}

assert.equal((await json(request, '/api/license')).mode, 'Trial')
await request('/api/databases', { status: 409 })
await request('/api/users', post({ ...viewer, displayName: 'Fixture viewer', role: 'Viewer' }))
await other('/api/auth/login', post(viewer))
await session()(registry, { status: 401 })
await request(registry, { ...post({}, 400), csrf: false })

const key = await json(request, '/api/explorer/key')
const publicKey = createPublicKey({ key: Buffer.from(key.publicKey, 'base64'), type: 'spki', format: 'der' })
const encryptedPassword = publicEncrypt({ key: publicKey, padding: constants.RSA_PKCS1_OAEP_PADDING, oaepHash: 'sha256' },
  Buffer.from(JSON.stringify({ n: key.nonce, p: sqlPassword }))).toString('base64')
const connection = {
  name: 'Fixture reader', host: '127.0.0.1', port: Number(process.env.PLANTREPORT_TEST_SQL_PORT ?? 15433),
  authMode: 'Sql', userName: 'fixture_reader', encrypt: true, trustServerCertificate: true,
}
const created = await json(request, registry, post({ ...connection, keyId: key.keyId, encryptedPassword }))
const id = created.connection.id
assert.equal(created.connection.hasPassword, true)
assert.deepEqual(created.server.writePermissions, [])
assert.ok(!JSON.stringify(created).includes(sqlPassword))
await request(`${registry}/${id}`, put({ ...connection, name: 'Fixture reader updated' }, 200))
await request(`${registry}/${id}/default`, put({}))
assert.equal((await json(request, registry))[0].id, id)
assert.deepEqual(await json(other, registry), [])
await other(`${registry}/${id}/databases`, { status: 404 })
await other(`/api/databases?connectionId=${id}`, { status: 404 })
await other(`${registry}/${id}/sharing?shared=true`, put({}, 403))

const dbQuery = new URLSearchParams({ connectionId: id, database })
assert.ok((await json(request, `${registry}/${id}/databases`)).some((db) => db.name === database && db.accessible))
assert.ok((await json(request, `/api/databases?${dbQuery}`)).some((db) => db.name === database))
await request(`${registry}/${id}/sharing?shared=true`, put({}))
const shared = (await json(other, registry))[0]
assert.equal(shared.id, id)
assert.equal(shared.owned, false)
assert.equal(shared.userName, null)
await other(`/api/reports/options?${dbQuery}`)
await request(`${registry}/${id}/sharing?shared=false`, put({}))
await other(`/api/reports/options?${dbQuery}`, { status: 404 })

const selection = { database, schema: 'dbo', table: 'AuditLog', columns: ['Id', 'TimeStamp', 'Message'] }
assert.ok((await json(request, `${registry}/${id}/tables?database=${database}`)).some((table) => table.name === 'AuditLog'))
assert.ok((await json(request, `${registry}/${id}/columns?database=${database}&schema=dbo&table=AuditLog`)).some((column) => column.name === 'Message'))
const preview = await json(request, `${registry}/${id}/preview`, post(selection))
assert.ok(preview.rows.length > 0)
const filtered = await json(request, `${registry}/${id}/preview`, post({
  ...selection, filter: { column: 'Message', contains: 'zzzz_fixture_no_matching_record' },
}))
assert.equal(filtered.rows.length, 0)

const options = await json(request, `/api/reports/options?${dbQuery}`)
const targets = [
  { kind: 'AuditTrail', table: 'dbo.AuditLog' },
  { kind: 'Alarms', table: 'dbo.AlarmServer' },
  { kind: 'DataLog', table: 'dbo.BatchHeader_00' },
]
await mkdir(output, { recursive: true })
const hashes = []
async function checkExport(path, payload, stem, format) {
  const response = await request(path, post({ ...payload, format }))
  const bytes = Buffer.from(await response.arrayBuffer())
  assert.equal(bytes.subarray(0, format === 'pdf' ? 5 : 2).toString(), format === 'pdf' ? '%PDF-' : 'PK')
  const hash = createHash('sha256').update(bytes).digest('hex').toUpperCase()
  assert.equal(response.headers.get('x-content-sha256'), hash)
  hashes.push(hash)
  await writeFile(join(output, `${stem}.${format}`), bytes)
}
const previews = { explorer: preview }
for (const target of targets) {
  assert.ok(options.some((option) => option.kind === target.kind && option.table === target.table))
  const report = { connectionId: id, database, ...target, ascending: true, pageSize: 30 }
  const result = await json(request, '/api/reports/query', post(report))
  assert.ok(result.rows.length > 0)
  previews[target.kind] = result
  for (const format of ['pdf', 'xlsx']) {
    await checkExport('/api/reports/export', { report }, target.kind, format)
  }
}
const recipe = options.find((option) => option.table === 'dbo.Demo_Recipe')
assert.equal(recipe?.kind, 'DataLog')
assert.deepEqual(recipe.timeColumns, [])
assert.equal(recipe.canSearchText, true)
assert.ok(!options.some((option) => option.table === 'dbo.Users'))
const recipeReport = { connectionId: id, database, kind: recipe.kind, table: recipe.table, search: 'Recipe B' }
const recipeRows = await json(request, '/api/reports/query', post(recipeReport))
assert.equal(recipeRows.total, 1)
assert.equal(recipeRows.rows[0][0], 'Recipe B')
await request('/api/reports/query', post({ ...recipeReport, timeColumn: 'RecipeName' }, 400))
const batch = { connectionId: id, database, kind: 'DataLog', table: 'dbo.BatchHeader_00', timeColumn: 'TimeStamp',
  from: '2023-11-12T06:00', to: '2023-11-12T06:08', ascending: true }
const batchRows = await json(request, '/api/reports/query', post(batch))
assert.equal(batchRows.timeColumn, 'TimeStamp')
assert.equal(batchRows.total, 2)
for (const format of ['pdf', 'xlsx']) {
  await checkExport('/api/reports/export', { report: recipeReport }, 'generic-recipe', format)
  await checkExport('/api/reports/export', { report: batch }, 'filtered-batch', format)
}
for (const format of ['pdf', 'xlsx']) {
  await checkExport(`${registry}/${id}/export`, selection, 'explorer', format)
}
await writeFile(join(output, 'previews.json'), JSON.stringify(previews, null, 2))
const audit = await json(request, '/api/audit?pageSize=100')
for (const hash of hashes) assert.ok(JSON.stringify(audit).includes(hash))
assert.equal((await json(request, '/api/audit/verify')).valid, true)
console.log(`Verified authorized discovery, preview, sharing and revocation, and ${hashes.length} exports with matching audit hashes.`)
