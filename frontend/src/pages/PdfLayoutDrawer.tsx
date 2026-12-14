import { Alert, Button, Checkbox, Drawer, FileInput, Group, Paper, Select, Stack, Text, TextInput } from '@mantine/core'
import { useState } from 'react'
import { api } from '../api'
import { notifyOk } from '../notify'

type Align = 'left' | 'center' | 'right'
type PdfLayout = {
  companyTitle: string; headerText: string; footerText: string
  headerAlignment: Align; footerAlignment: Align; logoAlignment: Align; logoPng: string | null
  headerShowCompanyTitle: boolean; headerShowReportTitle: boolean; headerShowPrintedAt: boolean
  headerShowPrintedBy: boolean; headerShowRole: boolean; headerShowReportType: boolean; headerShowPageNumbers: boolean
  headerShowWindowsDesktopOperator: boolean; headerShowWindowsServiceAccount: boolean
  footerShowCompanyTitle: boolean; footerShowReportTitle: boolean; footerShowPrintedAt: boolean
  footerShowPrintedBy: boolean; footerShowRole: boolean; footerShowReportType: boolean; footerShowPageNumbers: boolean
  footerShowWindowsDesktopOperator: boolean; footerShowWindowsServiceAccount: boolean
}
const endpoint = '/api/settings/pdf-layout'
const alignments = [{value:'left',label:'Left'}, {value:'center',label:'Center'}, {value:'right',label:'Right'}]
const detailFields = [
  ['headerShowCompanyTitle','Company / site title'],
  ['headerShowReportTitle','Report title'],
  ['headerShowPrintedAt','Print date and time'],
  ['headerShowPrintedBy','Printed by'],
  ['headerShowRole','PlantReport role'],
  ['headerShowReportType','Report type'],
  ['headerShowPageNumbers','Page number and total'],
  ['headerShowWindowsDesktopOperator','Windows desktop operator'],
  ['headerShowWindowsServiceAccount','Windows backend/service account'],
] as const
const footerDetailFields = [
  ['footerShowCompanyTitle','Company / site title'],
  ['footerShowReportTitle','Report title'],
  ['footerShowPrintedAt','Print date and time'],
  ['footerShowPrintedBy','Printed by'],
  ['footerShowRole','PlantReport role'],
  ['footerShowReportType','Report type'],
  ['footerShowPageNumbers','Page number and total'],
  ['footerShowWindowsDesktopOperator','Windows desktop operator'],
  ['footerShowWindowsServiceAccount','Windows backend/service account'],
] as const

export default function PdfLayoutDrawer({ readOnly }: { readOnly: boolean }) {
  const [opened,setOpened] = useState(false)
  const [draft,setDraft] = useState<PdfLayout | null>(null)
  const [busy,setBusy] = useState(false)
  const [reading,setReading] = useState(false)
  const [error,setError] = useState('')
  const set = <K extends keyof PdfLayout>(key: K, value: PdfLayout[K]) =>
    setDraft(current => current && ({ ...current, [key]: value }))
  const errorText = (e: unknown) => e instanceof Error ? e.message : String(e)

  async function open() {
    setOpened(true); setDraft(null); setError(''); setBusy(true)
    try { setDraft(await api.get<PdfLayout>(endpoint)) }
    catch(e) { setError(errorText(e)) }
    finally { setBusy(false) }
  }

  async function chooseLogo(file: File | null) {
    if (!file) return
    setError('')
    if (file.type !== 'image/png' || file.size > 160_000) { setError('Choose a PNG logo up to 160 KB.'); return }
    setReading(true)
    try {
      const data = new Uint8Array(await file.arrayBuffer())
      set('logoPng', btoa(Array.from(data, b => String.fromCharCode(b)).join('')))
    } catch(e) { setError(errorText(e)) }
    finally { setReading(false) }
  }

  async function save() {
    if (!draft || readOnly || busy || reading) return
    setBusy(true); setError('')
    try {
      await api.put(endpoint, draft)
      notifyOk('PDF layout saved')
      setOpened(false)
    } catch(e) { setError(errorText(e)) }
    finally { setBusy(false) }
  }

  return <>
    <Button variant="subtle" onClick={open}>Customize PDF</Button>
    <Drawer opened={opened} onClose={() => { if (!busy && !reading) setOpened(false) }} position="right" title="Customize PDF" size="md">
      <Stack gap="md">
        <Text size="sm" c="dimmed">Site-wide layout for future PDF exports from Reports, Data Explorer and saved history. Excel is unchanged.</Text>
        {readOnly && <Alert color="yellow">PDF settings are view-only while the license is read-only.</Alert>}
        {error && <Alert color="red" role="alert">{error}</Alert>}
        {busy && !draft && <Text size="sm">Loading PDF settings…</Text>}
        {draft && <fieldset disabled={readOnly || busy || reading} style={{border:0,padding:0,margin:0,minWidth:0}}>
          <Stack gap="md">
            <FileInput label="Company logo (PNG)" description="Up to 160 KB and 1200 × 600 pixels" accept="image/png" value={null} onChange={chooseLogo} placeholder={draft.logoPng ? 'Replace logo' : 'Choose a PNG file'} />
            {draft.logoPng && <Group justify="space-between">
              <img src={'data:image/png;base64,'+draft.logoPng} alt="Company logo" style={{maxWidth:100,maxHeight:46,objectFit:'contain'}} />
              <Button variant="subtle" color="red" onClick={() => set('logoPng',null)}>Remove logo</Button>
            </Group>}
            <Select label="Logo position" data={alignments} value={draft.logoAlignment} allowDeselect={false} onChange={x => x && set('logoAlignment',x as Align)} />
            <TextInput label="Company title" description="Leave blank to use the site name." maxLength={80} value={draft.companyTitle} onChange={e=>set('companyTitle',e.currentTarget.value)} />
            <TextInput label="Header text" maxLength={120} value={draft.headerText} onChange={e=>set('headerText',e.currentTarget.value)} />
            <Select label="Header text alignment" data={alignments} value={draft.headerAlignment} allowDeselect={false} onChange={x=>x && set('headerAlignment',x as Align)} />
            <TextInput label="Footer text" maxLength={120} value={draft.footerText} onChange={e=>set('footerText',e.currentTarget.value)} />
            <Select label="Footer text alignment" data={alignments} value={draft.footerAlignment} allowDeselect={false} onChange={x=>x && set('footerAlignment',x as Align)} />
            <Paper p="sm" withBorder><Stack gap="sm">
              <Text fw={600} size="sm">Header print details</Text>
              {detailFields.map(([key,label])=><Checkbox key={key} label={label} checked={draft[key]} onChange={e=>set(key,e.currentTarget.checked)} />)}
            </Stack></Paper>
            <Paper p="sm" withBorder><Stack gap="sm">
              <Text fw={600} size="sm">Footer print details</Text>
              {footerDetailFields.map(([key,label])=><Checkbox key={key} label={label} checked={draft[key]} onChange={e=>set(key,e.currentTarget.checked)} />)}
            </Stack></Paper>
            <Group justify="end">
              <Button variant="default" onClick={()=>setOpened(false)}>Cancel</Button>
              <Button loading={busy} onClick={save}>Save PDF layout</Button>
            </Group>
          </Stack>
        </fieldset>}
        {!busy && !draft && <Button variant="default" onClick={open}>Retry</Button>}
      </Stack>
    </Drawer>
  </>
}
