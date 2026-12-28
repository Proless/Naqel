import type { Page } from '@playwright/test'

// Real-Debrid's page of the account's torrents and downloads, as its plugin answers it while the user is signed in, given
// here, as signing in needs the real one: both lists, what was added to Naqel, adding it and deleting it there

export const accountPage = '/pages/real-debrid/account'
export const plugin = 'Naqel.Plugin.RealDebrid'

export type Asked = { action: string | null; rows: string[]; values: Record<string, string> }
export type Entry = { id: string; name: string; size: number; minute: number; state: string; added?: boolean; progress?: number; link: string }

export const entries: Entry[] = [
  { id: 'download:7:D2', name: 'A film with a rather long name that says everything about it (2026) 2160p.mkv', size: 14_200_000_000, minute: 40, state: 'Ready', link: 'https://hoster.example/film' },
  { id: 'torrent:7:T2', name: 'ubuntu-24.04.1-desktop-amd64.iso', size: 6_200_000_000, minute: 30, state: 'Downloading', progress: 0.45, link: 'real-debrid://real-debrid.com/torrents/T2/ubuntu-24.04.1-desktop-amd64.iso' },
  { id: 'torrent:7:T1', name: 'Holiday photos', size: 812_000_000, minute: 20, state: 'Awaiting file selection', link: 'real-debrid://real-debrid.com/torrents/T1/Holiday%20photos' },
  { id: 'download:7:D1', name: 'manual.pdf', size: 12_400_000, minute: 10, state: 'Ready', added: true, link: 'https://hoster.example/manual' },
]

const field = (key: string, title: string, kind: string, value: string, more = {}) => ({ key, title, kind, description: null, default: value, choices: [], choiceTitles: {}, choiceFacts: {}, multiple: false, visibleWhen: null, required: false, multiline: false, group: null, advanced: false, ...more })
const cell = (value: string | number | null) => (typeof value === 'string' ? { number: null, text: value } : { number: value, text: null })
const time = (minute: number) => Date.UTC(2026, 11, 24, 10, minute) / 1000

/** What's copied of an entry: a torrent's magnet link, or where Real-Debrid has a download. */
export const copiedOf = (entry: Entry) => (entry.id.startsWith('torrent:') ? `magnet:?xt=urn:btih:${entry.id.slice(-2)}&dn=${encodeURIComponent(entry.name)}` : `https://download.example/${entry.id.slice(-2)}`)

function listOf(key: 'torrents' | 'downloads', title: string, there: readonly Entry[], matches: (entry: Entry) => boolean): object {
  const all = there.filter((entry) => entry.id.startsWith(key === 'torrents' ? 'torrent:' : 'download:'))
  const found = all.filter(matches)
  const none = all.length === 0 ? { text: `No ${key}`, key: `texts.${key}.none` } : { text: `No matching ${key}`, key: `texts.${key}.noMatch` }
  const progress = found.some((entry) => entry.progress != null)
  const columns = [['name', 'Name', 'Text'], ['size', 'Size', 'Bytes'], ['added', 'Date', 'Time'], ['state', 'Status', 'Text'], ['naqel', 'Naqel', 'Text'], ...(progress ? [['progress', 'Progress', 'Percent']] : [])]
  const copy = key === 'torrents' ? { key: 'copyMagnetLink', title: 'Copy magnet link' } : { key: 'copyDownloadLink', title: 'Copy download link' }
  const table = {
    type: 'table',
    key,
    title,
    empty: null,
    selectable: true,
    columns: columns.map(([key, title, kind]) => ({ key, title, kind })),
    rows: found.map((entry) => ({ id: entry.id, image: '', imageType: null, copyTexts: { [copy.key]: copiedOf(entry) }, cells: [entry.name, entry.size, time(entry.minute), entry.state, entry.added ? 'Added' : 'Not added', ...(progress ? [entry.progress ?? null] : [])].map(cell) })),
    actions: [
      { key: 'add', title: 'Add to Naqel', kind: 'Secondary', url: null, confirm: null },
      { ...copy, kind: 'Secondary', url: null, confirm: null, copies: true },
      { key: 'delete', title: 'Delete from Real-Debrid', kind: 'Danger', url: null, confirm: 'The selected items will be permanently deleted from your Real-Debrid account. Downloaded files are kept. Transfers still waiting for Real-Debrid may fail.' },
    ],
  }
  return { type: 'group', key, title, blocks: [found.length > 0 ? table : { type: 'text', ...none, arguments: {} }] }
}

function viewOf(there: readonly Entry[], values: Record<string, string>): object {
  const filter = values.filter ?? 'all'
  const name = values.name ?? ''
  const matches = (entry: Entry) => (filter === 'all' || (entry.added ?? false) === (filter === 'added')) && entry.name.toLowerCase().includes(name.toLowerCase())
  const facts = [
    { key: 'account', title: 'Account', kind: 'Text', number: null, text: 'alice' },
    { key: 'premium', title: 'Premium until', kind: 'Time', number: Date.UTC(2027, 2, 4, 10, 20) / 1000, text: null },
    { key: 'active', title: 'Active torrents', kind: 'Count', number: 1, text: null },
  ]
  return {
    title: null, image: '', imageType: null, facts: [], refreshOn: ['filter', 'name'],
    blocks: [
      { type: 'facts', facts },
      { type: 'fields', fields: [field('filter', 'Filter', 'Choice', filter, { choices: ['all', 'notAdded', 'added'], choiceTitles: { all: 'All', notAdded: 'Not added', added: 'Added' } }), field('name', 'Filter by name', 'Text', name)] },
      listOf('torrents', 'Torrents', there, matches),
      listOf('downloads', 'Downloads', there, matches),
    ],
  }
}

/** The page's own words and what it lists, as the plugin answers them first. */
export const accountView = (): object => viewOf(entries, {})

/** Has the plugin show its page, as while the user is signed in, and answer it from what's there, which deleting changes; what it was asked. */
export async function answerAccountPage(page: Page): Promise<Asked[]> {
  const asked: Asked[] = []
  let there = [...entries]
  await page.route('**/api/v1/plugins', async (route) => {
    const plugins = (await (await route.fetch()).json()) as { id: string; pages: object[] }[]
    const pages = [{ key: 'account', title: 'Real-Debrid', icon: 'Download', description: 'Manage the torrents and downloads in your Real-Debrid account.', live: true, service: 'real-debrid' }]
    await route.fulfill({ json: plugins.map((each) => (each.id === plugin ? { ...each, pages } : each)) })
  })
  await page.route(`**/api/v1/plugins/${plugin}/pages/account`, (route) => {
    const request = route.request().postDataJSON() as Asked
    asked.push(request)
    const rows = request.rows.map((row) => there.find((entry) => entry.id === row)!)
    if (request.action === 'add') return route.fulfill({ json: { view: null, links: rows.map((entry) => entry.link), resolver: 'real-debrid', message: null } })
    if (request.action === 'delete') there = there.filter((entry) => !request.rows.includes(entry.id))
    return route.fulfill({ json: { view: viewOf(there, request.values), links: [], resolver: null, message: request.action ? 'Deleted from Real-Debrid' : null } })
  })
  return asked
}
