import { Alert, Button, CopyButton, Group, Select, Stack, Text, Textarea, TextInput } from '@mantine/core'
import { useState } from 'react'

// Generate only a preview. No permission-changing SQL is sent to the service.
function permissionScript(login: string, database: string, schema: string, table: string) {
  if ([login, database, schema, table].some(s => !s.trim() || s.length > 128 || /[\r\n]|\$\(/.test(s))) return ''
  if (['sa', 'dbo', 'guest', 'public'].includes(login.toLowerCase())) return ''
  const id = (s: string) => '[' + s.replaceAll(']', ']]') + ']'
  const lit = (s: string) => "N'" + s.replaceAll("'", "''") + "'"
  const object = id(schema) + '.' + id(table)
  return [
    '-- DBA review required. Confirm the instance, runtime identity and approved object.',
    'USE ' + id(database) + ';',
    'SET XACT_ABORT ON;',
    'BEGIN TRANSACTION;',
    'IF SUSER_SID(' + lit(login) + ") IS NULL THROW 51000, 'Verify the server login first.', 1;",
    'IF OBJECT_ID(' + lit(object) + ") IS NULL THROW 51001, 'Verify the object first.', 1;",
    'IF USER_ID(' + lit(login) + ') IS NULL',
    '    CREATE USER ' + id(login) + ' FOR LOGIN ' + id(login) + ';',
    'IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = ' + lit(login) +
      ' AND sid = SUSER_SID(' + lit(login) + ")) THROW 51002, 'User SID mismatch. Stop and review.', 1;",
    'GRANT SELECT ON OBJECT::' + object + ' TO ' + id(login) + ';',
    'COMMIT;',
  ].join('\n')
}

export default function AccessGuide({ databases, login, admin, retry, busy }: {
  databases: string[], login?: string, admin: boolean, retry: () => void, busy: boolean
}) {
  const [database, choose] = useState<string | null>(null)
  const [schema, setSchema] = useState('dbo')
  const [table, setTable] = useState('')
  const sql = admin && login && database && databases.includes(database) ? permissionScript(login, database, schema, table) : ''
  return <Alert color="orange" title="SQL Server lists databases this connection cannot open">
    <Stack gap="xs">
      <Text size="sm">Test the connection to identify the SQL login seen by the server. Your SSMS session may use another account.
        Ask your DBA to check the login, database user mapping and SELECT rights on approved objects.</Text>
      <Group>
        <Button variant="light" onClick={retry} loading={busy}>Test identity and refresh access</Button>
        {login && <Text size="sm">SQL login at last test · {login}</Text>}
      </Group>
      {admin && login && <details>
        <summary>Prepare a read-only grant for DBA review</summary>
        <Stack gap="xs">
          <Text size="sm">Confirm the target with the DBA. PlantReport never executes this script. After approval and execution in a separate administrator session, retest above.</Text>
          <Group>
            <Select label="Restricted database" data={databases} value={database} onChange={choose} />
            <TextInput label="Schema" value={schema} onChange={e => setSchema(e.currentTarget.value)} />
            <TextInput label="Approved table or view" value={table} onChange={e => setTable(e.currentTarget.value)} />
          </Group>
          {sql && <>
            <Textarea label="DBA script preview" value={sql} readOnly autosize />
            <CopyButton value={sql}>{({ copied, copy }) => <Button onClick={copy}>{copied ? 'Copied' : 'Copy for DBA'}</Button>}</CopyButton>
          </>}
        </Stack>
      </details>}
    </Stack>
  </Alert>
}
