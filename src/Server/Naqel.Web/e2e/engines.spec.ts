import { expect, test } from '@playwright/test'
import { job, takeAdded } from './jobs'
import { itemIn, itemsIn, newOf, pasteLinks, sendTo } from './new'
import { screenshots, servers, settled } from './servers'

test.use({ baseURL: servers.open })

// What the engines say as data: about each transfer, in its row and details, and about themselves, on their plugin's
// row; the jobs and the engines' facts are answered here, as a running torrent's would be
const torrentFacts = [
  { key: 'seeds', title: 'Seeds', kind: 'Count', number: 4 },
  { key: 'peers', title: 'Peers', kind: 'Count', number: 12 },
  { key: 'ratio', title: 'Ratio', kind: 'Ratio', number: 0.42 },
  { key: 'uploaded', title: 'Uploaded', kind: 'Bytes', number: 588e6 },
]
const torrent = job('t1', 'Transferring', 'magnet:?xt=urn:btih:abc&dn=film', 'film.mkv', 400e6, 1.4e9, 3e6, { engine: 'bittorrent', resolver: 'bittorrent', settings: { files: '0,2' } })
const video = job('v1', 'Transferring', 'https://www.youtube.com/watch?v=jNQXAC9IVRw', 'Me at the zoo.webm', 2e5, 5e5, 1e5, { engine: 'ytdlp', resolver: 'ytdlp', data: { addedBy: 'Naqel.Plugin.YtDlp' }, settings: { quality: '720p', subtitles: 'de,en', playlist: 'true' } })
const jobs = [
  { ...torrent, progress: { ...torrent.progress, facts: torrentFacts } },
  job('h1', 'Transferring', 'https://example.test/file.iso', 'file.iso', 100e6, 800e6, 5e6),
  video,
]
// yt-dlp's settings for a transfer: those whose choices depend on the video have none until it's looked at
const choice = (key: string, title: string, more: object = {}) => ({ key, title, kind: 'Choice', choices: [], choiceTitles: {}, choiceFacts: {}, multiple: false, ...more })
const quality = choice('quality', 'Quality', { choiceTitles: { best: 'Best', audio: 'Audio only', formats: 'Choose formats' } })
const videoFormat = choice('videoFormat', 'Video format')
const container = choice('container', 'Save as', { choices: ['auto', 'mp4', 'mkv'], choiceTitles: { auto: 'Original' }, default: 'auto' })
const audioFile = choice('audioFile', 'Save audio as', { choices: ['original', 'mp3'], choiceTitles: { original: 'Original' }, default: 'original' })
const subtitles = choice('subtitles', 'Subtitles', { multiple: true })
const playlist = { key: 'playlist', title: 'Whole playlist', kind: 'Boolean', description: 'Downloads every video of the playlist the link is in', default: 'false', choices: [], choiceTitles: {} }
const pace = { key: 'pace', title: 'Pace', kind: 'Choice', choices: ['slow', 'fast'], choiceTitles: { slow: 'Slowly', fast: 'Fast' } }

// What yt-dlp finds: a video of two heights in a playlist, or the playlist once that's chosen
const visibleWhen = (...values: string[]) => ({ key: 'quality', values })
const size = (number: number) => ({ key: 'size', title: 'Size', kind: 'Bytes', number })
const picture = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=='
const item = (id: string, title: string, facts: object[], children: object[] = [], link: string | null = null) => ({ id, title, facts, children, chosen: true, link, folder: link ? 'At the zoo' : '' })
const duration = (number: number) => ({ key: 'duration', title: 'Duration', kind: 'Duration', number })
const inspectVideo = (whole: boolean) => ({
  title: whole ? 'At the zoo' : 'Me at the zoo',
  image: picture,
  imageType: 'image/png',
  facts: whole ? [{ key: 'videos', title: 'Videos', kind: 'Count', number: 3 }] : [{ key: 'duration', title: 'Duration', kind: 'Duration', number: 79 }, { key: 'channel', title: 'Channel', kind: 'Text', text: 'jawed' }],
  blocks: [
    { type: 'fields', fields: fieldsOf(whole) },
    // The playlist's videos, to choose from
    ...(whole ? [{ type: 'items', key: 'videos', title: 'Videos', items: ['Me at the zoo', 'Back at the zoo', 'Elephants'].map((title, i) => item(`${i + 1}`, title, [duration(79 - i)], [], `https://www.youtube.com/watch?v=zoo${i + 1}`)), listSettings: ['playlist'], hasMore: true }] : []),
  ],
  refreshOn: ['playlist'],
})
// What BitTorrent finds in a torrent: its files, in folders; or a block of a kind this UI doesn't know, which it leaves out
const inspectAlbum = () => ({
  title: 'Album',
  facts: [size(112e6), { key: 'files', title: 'Files', kind: 'Count', number: 3 }],
  blocks: [
    { type: 'chart', points: [1, 2, 3] },
    { type: 'items', key: 'files', title: 'Files', items: [item('folder-0', 'disc', [size(96e6)], [item('0', 'one.flac', [size(64e6)]), item('1', 'two.flac', [size(32e6)])]), item('2', 'cover.jpg', [size(16e6)])] },
  ],
  refreshOn: [],
})
const fieldsOf = (whole: boolean) => [
    {
      ...quality,
      choices: ['best', '1080p', '720p', 'audio', ...(whole ? [] : ['formats'])],
      default: 'best',
      choiceFacts: whole ? {} : { '1080p': [{ key: 'fps', title: 'Frame rate', kind: 'Text', text: '60 fps' }, size(52e6)], '720p': [size(12e6)] },
    },
    ...(whole ? [] : [{ ...videoFormat, choices: ['303', '137'], default: '303', choiceTitles: { 303: '1080p · webm · vp9 · 303', 137: '1080p · mp4 · avc1 · 137' }, visibleWhen: visibleWhen('formats') }]),
    { ...container, visibleWhen: visibleWhen('best', '1080p', '720p', 'formats') },
    { ...audioFile, visibleWhen: visibleWhen('audio') },
    { ...subtitles, choices: ['de', 'en'], choiceTitles: { de: 'Deutsch', en: 'English' }, visibleWhen: visibleWhen('best', '1080p', '720p', 'formats') },
    { ...playlist, default: whole ? 'true' : 'false' },
  ]
const engines = [
  {
    name: 'bittorrent',
    title: 'BitTorrent',
    pluginId: 'Naqel.Plugin.BitTorrent',
    capabilities: { pause: true, jobLimits: true, engineLimits: true, deleteData: true, seeding: true, jobViews: true },
    facts: [
      { key: 'port', title: 'Port', kind: 'Text', text: '6881' },
      { key: 'dht', title: 'DHT nodes', kind: 'Count', number: 212 },
    ],
  },
  {
    name: 'ytdlp',
    title: 'yt-dlp',
    pluginId: 'Naqel.Plugin.YtDlp',
    capabilities: { pause: true, jobLimits: true, engineLimits: false, deleteData: true, seeding: false, acceptsAnyLink: true },
    facts: [],
  },
  { name: 'naqel', title: 'Direct', pluginId: null, capabilities: { pause: true, jobLimits: true, engineLimits: true, deleteData: true, seeding: false }, facts: [] },
]
// Every engine is a resolver for its own links, and Real-Debrid one that Naqel's own engine works for
const resolvers = [
  { name: 'bittorrent', title: 'BitTorrent', engine: 'bittorrent', pluginId: 'Naqel.Plugin.BitTorrent', acceptsAnyLink: false, needs: 'RandomAccess', jobSettings: [pace] },
  { name: 'ytdlp', title: 'yt-dlp', engine: 'ytdlp', pluginId: 'Naqel.Plugin.YtDlp', acceptsAnyLink: true, needs: 'LocalFolder', jobSettings: [quality, videoFormat, container, audioFile, subtitles, playlist] },
  { name: 'real-debrid', title: 'Real-Debrid', engine: 'naqel', pluginId: 'Naqel.Plugin.RealDebrid', acceptsAnyLink: false, jobSettings: [] },
  { name: 'naqel', title: 'Direct', engine: 'naqel', pluginId: null, acceptsAnyLink: false, jobSettings: [] },
]
const resolversOf = (link: string) => (link.startsWith('magnet:') ? ['bittorrent', 'real-debrid'] : link.includes('youtube') ? ['ytdlp', 'naqel'] : ['naqel'])

test.beforeEach(async ({ page }) => {
  await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: jobs }))
  await page.route('**/api/v1/engines', (route) => route.fulfill({ json: engines }))
  await page.route('**/api/v1/resolvers', (route) => route.fulfill({ json: resolvers }))
  await page.route('**/api/v1/resolvers/find', (route) => {
    const { links } = route.request().postDataJSON() as { links: string[] }
    return route.fulfill({ json: links.map((link) => ({ names: resolversOf(link), automatic: resolversOf(link)[0] })) })
  })
})

test("every engine's transfers are in one list, each with what its engine says about it", async ({ page }) => {
  await page.goto('/transfers')
  await expect(page.locator('[data-job]')).toHaveCount(3)
  // No page of an engine's own: the side bar lists none, and its old address leads to every transfer
  await expect(page.getByRole('navigation', { name: 'Sections' }).getByRole('link', { name: /^BitTorrent/ })).toHaveCount(0)
  const row = page.locator('[data-job="t1"]')
  await expect(row).toContainText('Seeds 4 · Peers 12 · Ratio')

  await row.getByRole('button', { name: 'film.mkv', exact: true }).click()
  const details = page.getByTestId('details')
  await expect(details.locator('[data-fact="peers"]')).toHaveText('12')
  await expect(details.locator('[data-fact="uploaded"]')).toHaveText(/588 MB/)
  await expect(details).toContainText('BitTorrent')
  // The files chosen are those it lists, not a setting to read
  await expect(details.locator('[data-setting="files"]')).toHaveCount(0)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/transfer-facts.png` })

  await page.goto('/transfers/bittorrent')
  await expect(page).toHaveURL(/\/transfers$/)
  await expect(page.locator('[data-job]')).toHaveCount(3)
})

// What BitTorrent shows of a running torrent each time it's asked: its peers, its trackers and itself
const column = (key: string, title: string, kind = 'Text') => ({ key, title, kind })
const text = (value: string) => ({ text: value })
const number = (value: number) => ({ number: value })
const peer = (address: string, client: string, has: number, downloading: number, uploading: number) => ({
  id: address,
  cells: [text(address), text(client), number(has), number(downloading), number(uploading)],
})
const trackerRow = (address: string, status: string, seeds: number | null, peers: number | null, message: string | null) => ({
  id: address,
  cells: [text(address), text(status), seeds === null ? {} : number(seeds), peers === null ? {} : number(peers), message === null ? {} : text(message)],
})
const table = (key: string, title: string, columns: object[], rows: object[], empty: string) => ({ type: 'table', key, title, columns, rows, empty })
const torrentView = (peers: object[]) => ({
  title: null,
  image: '',
  imageType: null,
  facts: [],
  refreshOn: [],
  blocks: [
    {
      type: 'group',
      key: 'peers',
      title: 'Peers',
      blocks: [
        table('peers', 'Peers', [column('address', 'Address'), column('client', 'Client'), column('progress', 'Progress', 'Percent'), column('downloading', 'Downloading', 'Rate'), column('uploading', 'Uploading', 'Rate')], peers, 'No connected peers.'),
      ],
    },
    {
      type: 'group',
      key: 'trackers',
      title: 'Trackers',
      blocks: [
        table(
          'trackers',
          'Trackers',
          [column('address', 'Address'), column('status', 'Status'), column('seeds', 'Seeds', 'Count'), column('peers', 'Peers', 'Count'), column('message', 'Message')],
          [trackerRow('udp://tracker.example.org:1337/announce', 'Working', 4, 12, null), trackerRow('https://gone.example.net/announce', 'Failing', null, null, 'Connection refused')],
          'No trackers. Peers are found through DHT and peer exchange.',
        ),
      ],
    },
    {
      type: 'group',
      key: 'torrent',
      title: 'Torrent',
      blocks: [
        {
          type: 'facts',
          facts: [
            { key: 'infoHash', title: 'Info hash', kind: 'Text', text: 'c9e15763f722f23e98a29decdfae341b98d53056' },
            { key: 'pieces', title: 'Pieces', kind: 'Count', number: 5341 },
            { key: 'pieceSize', title: 'Piece size', kind: 'Bytes', number: 262144 },
            { key: 'has', title: 'Downloaded', kind: 'Percent', number: 0.2857 },
          ],
        },
      ],
    },
  ],
})
const seed = peer('203.0.113.7:51413', 'qBittorrent 4.6.2', 1, 1.5e6, 0)
const leech = peer('[2001:db8::42]:6881', 'Transmission 4.0.5', 0.4237, 6e5, 2.2e5)

test("a running torrent's details show its peers, trackers and itself as its engine sees them, asked for again while they're open", async ({ page }) => {
  const asked: string[] = []
  await page.route('**/api/v1/jobs/*/view', (route) => {
    asked.push(new URL(route.request().url()).pathname)
    // A peer more from the second time on, as one connected meanwhile
    return route.fulfill({ json: { view: torrentView(asked.length === 1 ? [seed] : [seed, leech]) } })
  })
  await page.setViewportSize({ width: 1920, height: 1000 })
  await page.goto('/transfers')
  await page.locator('[data-job="t1"]').getByRole('button', { name: 'film.mkv', exact: true }).click()
  const details = page.getByTestId('details')
  // A tab for each of its engine's groups, beside the transfer's own
  const tabs = details.getByTestId('details-tabs')
  await expect(tabs.getByRole('tab')).toHaveText(['Overview', 'Peers', 'Trackers', 'Torrent'])
  await expect(tabs.getByRole('tab', { name: 'Overview' })).toHaveAttribute('aria-selected', 'true')
  await expect(details.locator('[data-fact="peers"]')).toHaveText('12')
  expect(asked[0]).toBe('/api/v1/jobs/t1/view')

  await tabs.getByRole('tab', { name: 'Peers' }).click()
  const peers = details.locator('[data-table="peers"]')
  await expect(peers.getByRole('columnheader')).toHaveText(['Address', 'Client', 'Progress', 'Downloading', 'Uploading'])
  const first = peers.locator('[data-row="203.0.113.7:51413"]')
  await expect(first.locator('[data-column="progress"]')).toHaveText('100%')
  await expect(first.locator('[data-column="downloading"]')).toHaveText('1.5 MB/s')
  // It's asked again, and shows what's new
  await expect(peers.locator('[data-row]')).toHaveCount(2)
  await expect(peers.locator('[data-row="[2001:db8::42]:6881"] [data-column="progress"]')).toHaveText('42.3%')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/transfer-peers.png` })

  await tabs.getByRole('tab', { name: 'Trackers' }).click()
  const trackers = details.locator('[data-table="trackers"]')
  await expect(trackers.locator('tbody [data-column="status"]')).toHaveText(['Working', 'Failing'])
  // What a tracker doesn't say isn't known
  await expect(trackers.locator('[data-row="https://gone.example.net/announce"] [data-column="seeds"]')).toContainText('Unknown')
  await expect(trackers.locator('[data-row="https://gone.example.net/announce"] [data-column="message"]')).toHaveText('Connection refused')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/transfer-trackers.png` })

  await tabs.getByRole('tab', { name: 'Torrent' }).click()
  await expect(details.locator('[data-group="torrent"]')).toContainText('Piece size')
  await expect(details.locator('[data-group="torrent"]')).toContainText('28.5%')

  // On a phone, or beside the list of a smaller window, a peer below another, each value with its column's title
  await page.setViewportSize({ width: 375, height: 812 })
  await tabs.getByRole('tab', { name: 'Peers' }).click()
  await expect(peers.getByRole('columnheader').first()).toBeHidden()
  await expect(first.locator('[data-column="address"]')).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/transfer-peers-phone.png` })

  // Closed, it's asked for no more; and a transfer whose engine has no views has no tabs, and asks for none
  await page.keyboard.press('Escape')
  await expect(details).toHaveCount(0)
  const before = asked.length
  await page.locator('[data-job="h1"]').getByRole('button', { name: 'file.iso', exact: true }).click()
  await expect(details).toContainText('Direct')
  await expect(details.getByTestId('details-tabs')).toHaveCount(0)
  await page.waitForTimeout(2500)
  expect(asked.length).toBe(before)
})

type Inspect = { reference: string; resolver?: string; settings: Record<string, string> }

test("New has each link's resolver look at it, and sends it with what's chosen of what was found", async ({ page }) => {
  const posted = await takeAdded(page)
  const inspected: Inspect[] = []
  await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: jobs }))
  await page.route('**/api/v1/jobs/inspect', (route) => {
    const asked = route.request().postDataJSON() as Inspect
    inspected.push(asked)
    if (asked.reference.includes('private')) return route.fulfill({ status: 500, json: { code: 'Failed', detail: 'This video is private' } })
    if (asked.reference.includes('youtube')) return route.fulfill({ json: { resolver: 'ytdlp', view: inspectVideo(asked.settings.playlist === 'true') } })
    if (asked.reference.includes('album')) return route.fulfill({ json: { resolver: 'bittorrent', view: inspectAlbum() } })
    if (asked.reference.startsWith('magnet')) return route.fulfill({ json: { resolver: 'bittorrent', view: null } })
    return route.fulfill({ json: { resolver: 'naqel', view: null } })
  })
  await page.goto('/transfers')
  await page.locator('[data-job="v1"]').getByRole('button', { name: 'Me at the zoo.webm', exact: true }).click()
  await expect(page.getByTestId('details').locator('[data-setting="quality"]')).toHaveText('720p')
  await expect(page.getByTestId('details').locator('[data-setting="subtitles"]')).toHaveText('de, en')
  await expect(page.getByTestId('details').locator('[data-setting="playlist"]')).toHaveText('On')
  // And the plugin that added it, by its name
  await expect(page.getByTestId('details').getByTestId('added-by')).toHaveText('yt-dlp')
  await page.keyboard.press('Escape')

  const first = 'https://www.youtube.com/watch?v=one&list=zoo'
  const second = 'https://www.youtube.com/watch?v=two&list=zoo'
  const locked = 'https://www.youtube.com/watch?v=private'
  const magnet = 'magnet:?xt=urn:btih:abc'
  const album = 'magnet:?xt=urn:btih:def&dn=album'
  const file = 'https://example.test/file.iso'
  const adding = newOf(page)
  await pasteLinks(page, first, second, locked, magnet, album, file)
  await sendTo(page, /downloads/)

  // A row for each, with what there is to show of it
  const card = (link: string) => itemIn(page, link)
  await expect(card(first)).toContainText('Me at the zoo')
  await expect(card(first)).toContainText('Duration 1 min 19 s · Channel jawed')
  await expect(card(first)).toContainText('yt-dlp')
  await expect(card(first).locator('img')).toHaveJSProperty('complete', true)
  await expect(card(locked).getByRole('alert')).toHaveText('This video is private')
  await expect(card(magnet).getByRole('combobox', { name: 'Pace' })).toContainText('Default')
  await expect.poll(itemsIn(page)).toEqual([first, second, locked, magnet, album, file])
  await expect(adding.getByTestId('new-total')).toHaveText('6 transfers')
  expect(inspected.map((asked) => asked.reference).sort()).toEqual([first, second, locked, magnet, album, file].sort())
  expect(inspected.every((asked) => asked.resolver === undefined && Object.keys(asked.settings).length === 0)).toBe(true)

  // Only the qualities the video has, each with what there is to say about it
  await card(first).getByRole('combobox', { name: 'Quality' }).click()
  await expect(page.getByRole('option')).toHaveText(['Best', '1080p · 60 fps · 52 MB', '720p · 12 MB', 'Audio only', 'Choose formats'])
  await page.screenshot({ path: `${screenshots}/new-link-qualities.png` })
  // One that may be too large for the work folder says so, where it's worked on there before it's saved
  await page.getByRole('option', { name: /1080p/ }).click()
  await page.route('**/api/v1/settings/work-folder', (route) => route.fulfill({ json: { path: '/data/work', source: 'Configuration', limit: 100e6, used: 0, total: 500e9, startedWith: '/data/work' } }))
  const tooSmall = 'Me at the zoo may need up to 104 MB in the work folder, which holds 100 MB at most'
  await sendTo(page, 'Upload link…')
  await expect(adding.getByTestId('new-total')).toContainText(tooSmall)
  await sendTo(page, /downloads/)
  await expect(adding.getByTestId('new-total')).toHaveText('6 transfers')
  await card(first).getByRole('combobox', { name: 'Quality' }).click()
  // Picking the formats asks which, and only sound has no picture's file or subtitles
  await page.getByRole('option', { name: 'Audio only' }).click()
  await expect(card(first).locator('[data-setting]')).toHaveCount(3)
  await expect(card(first).getByRole('combobox', { name: 'Save audio as' })).toBeVisible()
  await card(first).getByRole('combobox', { name: 'Quality' }).click()
  await page.getByRole('option', { name: 'Choose formats' }).click()
  await card(first).getByRole('combobox', { name: 'Video format' }).click()
  await page.getByRole('option', { name: /avc1/ }).click()
  await card(first).getByLabel('Subtitles').click()
  await page.getByRole('option', { name: 'Deutsch' }).click()
  await page.getByRole('option', { name: 'English' }).click()
  await page.keyboard.press('Escape')
  await expect(card(first).getByLabel('Subtitles')).toContainText('Deutsch, English')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-links-found.png` })

  // The whole playlist is something else, so the engine looks again, and what was chosen stays where it still can be
  await card(second).getByRole('combobox', { name: 'Quality' }).click()
  await page.getByRole('option', { name: '720p' }).click()
  await card(second).getByRole('switch', { name: 'Whole playlist' }).click()
  await expect(card(second)).toContainText('At the zoo')
  await expect(card(second)).toContainText('Videos 3')
  await expect(card(second).getByRole('combobox', { name: 'Quality' })).toHaveText('720p')
  expect(inspected.at(-1)).toMatchObject({ reference: second, settings: { quality: '720p', playlist: 'true' } })
  // Its videos, all chosen, to leave some out
  const videos = card(second).getByRole('region', { name: 'Videos' })
  await expect(videos.getByRole('checkbox')).toHaveCount(3)
  await expect(videos).toContainText('3 of 3 selected')
  await videos.getByRole('checkbox', { name: 'Back at the zoo' }).click()
  await expect(videos).toContainText('2 of 3 selected')

  // A torrent's files, in their folders, with how big what's chosen is; a folder chooses all it holds
  const files = card(album).getByRole('region', { name: 'Files' })
  await expect(card(album)).toContainText('Album')
  await expect(files).toContainText('3 of 3 selected · 112 MB')
  await files.getByRole('checkbox', { name: 'two.flac' }).click()
  await expect(files).toContainText('2 of 3 selected · 80 MB')
  await expect(files.getByRole('checkbox', { name: 'disc' })).toHaveAttribute('aria-checked', 'mixed')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-torrent-files.png` })
  await files.getByRole('button', { name: 'Close disc' }).click()
  await expect(files.getByRole('checkbox')).toHaveCount(2)
  await files.getByRole('button', { name: 'Open disc' }).click()
  await expect(files.getByRole('checkbox')).toHaveCount(4)
  // With nothing chosen, there's nothing to add
  await files.getByRole('button', { name: 'None' }).click()
  await expect(files).toContainText('0 of 3 selected · 0 B')
  await adding.getByRole('button', { name: 'Add 6 transfers' }).click()
  await expect(adding).toContainText(`Select at least one item under Files for ${album}.`)
  expect(posted).toEqual([])
  await files.getByRole('button', { name: 'All' }).click()
  await files.getByRole('checkbox', { name: 'disc' }).click()
  await expect(files).toContainText('1 of 3 selected · 16 MB')

  // Each goes with its own, what's chosen of all there is only where it isn't all; one that couldn't be looked at may be added all the same
  await adding.getByRole('button', { name: 'Add 6 transfers' }).click()
  await expect(adding).toHaveCount(0)
  expect(posted).toEqual([
    expect.objectContaining({ reference: first, settings: { ytdlp: { quality: 'formats', videoFormat: '137', container: 'auto', subtitles: 'de,en', playlist: 'false' } } }),
    expect.objectContaining({ reference: second, settings: { ytdlp: { quality: '720p', container: 'auto', playlist: 'true', videos: '1,3' } } }),
    expect.not.objectContaining({ settings: expect.anything() }),
    expect.not.objectContaining({ settings: expect.anything() }),
    expect.objectContaining({ reference: album, settings: { bittorrent: { files: '2' } } }),
    expect.not.objectContaining({ settings: expect.anything() }),
  ])
})

test('a playlist becomes one transfer, or one for each of its videos, which go into the same folder and are called what it calls them', async ({ page }) => {
  await page.route('**/api/v1/jobs/inspect', (route) => {
    const { settings } = route.request().postDataJSON() as { settings: Record<string, string> }
    return route.fulfill({ json: { resolver: 'ytdlp', view: inspectVideo(settings.playlist === 'true') } })
  })
  const link = 'https://www.youtube.com/watch?v=jNQXAC9IVRw&list=PL1'
  await page.goto('/transfers')
  const adding = newOf(page)
  await pasteLinks(page, link)
  const card = itemIn(page, link)
  // One video has nothing to choose between
  await expect(card).toContainText('Me at the zoo')
  const ways = card.getByTestId('add-as')
  await expect(ways).toHaveCount(0)

  await card.getByRole('switch', { name: 'Whole playlist' }).click()
  await expect(ways.getByRole('tab', { name: 'Single transfer' })).toHaveAttribute('aria-selected', 'true')
  await expect(adding.getByRole('button', { name: 'Add transfer', exact: true })).toBeVisible()
  await ways.getByRole('tab', { name: 'Separate transfers' }).click()
  await expect(ways).toContainText('Only the 3 listed items are added.')
  await card.getByRole('region', { name: 'Videos' }).getByRole('checkbox', { name: 'Back at the zoo' }).click()
  await expect(adding.getByRole('button', { name: 'Add 2 transfers' })).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/one-for-each.png` })

  // None could be added: the playlist stays, with what was chosen
  const refused = await takeAdded(page, { code: 'InvalidArgument', message: 'Not now' })
  await adding.getByRole('button', { name: 'Add 2 transfers' }).click()
  await expect(card.getByRole('alert')).toHaveText('Not now')
  await expect.poll(itemsIn(page)).toEqual([link])
  await expect(adding.getByRole('button', { name: 'Add 2 transfers' })).toBeVisible()
  expect(refused).toHaveLength(2)

  await page.unroute('**/api/v1/jobs/batch')
  const added = await takeAdded(page)
  await adding.getByRole('button', { name: 'Add 2 transfers' }).click()
  await expect(adding).toHaveCount(0)
  const video = (id: string, title: string) => ({ reference: `https://www.youtube.com/watch?v=${id}`, title, folder: 'At the zoo', resolver: 'ytdlp', settings: { ytdlp: { quality: 'best', container: 'auto' } } })
  expect(added).toEqual([expect.objectContaining(video('zoo1', 'Me at the zoo')), expect.objectContaining(video('zoo3', 'Elephants'))])
})

test('the resolver chosen for all looks at every link again, and is the one that gets them', async ({ page }) => {
  const posted = await takeAdded(page)
  const inspected: Inspect[] = []
  await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: jobs }))
  await page.route('**/api/v1/jobs/inspect', (route) => {
    const asked = route.request().postDataJSON() as Inspect
    inspected.push(asked)
    return route.fulfill({ json: asked.resolver === 'ytdlp' ? { resolver: 'ytdlp', view: inspectVideo(false) } : { resolver: 'naqel', view: null } })
  })
  const link = 'https://example.test/talk.html'
  await page.goto('/transfers')
  const adding = newOf(page)
  await pasteLinks(page, link)
  await sendTo(page, /downloads/)
  // Each that takes the link, or any, is a choice behind More options, Automatic first
  const resolver = adding.getByTestId('resolver')
  await expect(resolver).toHaveCount(0)
  await adding.getByTestId('new-more').click()
  await expect(resolver).toContainText('Automatic')
  const choose = async (name: string) => {
    await resolver.click()
    await page.getByRole('option', { name, exact: true }).click()
  }
  await resolver.click()
  await expect(page.getByRole('option')).toHaveText(['Automatic', 'yt-dlp', 'Direct'])
  await page.keyboard.press('Escape')
  await expect(adding).toContainText('Uses the first resolver in the Settings order that supports the link.')
  await expect.poll(() => inspected.length).toBe(1)
  await expect(itemIn(page)).toContainText('This link appears to be a web page.')
  await choose('Direct')
  await expect(adding).toContainText('Accepts supported links only. Other links are not added.')
  // yt-dlp takes a page of any site, and finds its video
  await choose('yt-dlp')
  await expect(adding).toContainText("Accepts any link, including sites it doesn't explicitly support.")
  await expect(itemIn(page)).toContainText('Me at the zoo')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-resolver.png` })

  // Back on Automatic, what was found and chosen for yt-dlp is gone, and nothing of it is sent
  await choose('Automatic')
  await expect(itemIn(page)).not.toContainText('Me at the zoo')
  await choose('yt-dlp')
  await itemIn(page).getByRole('combobox', { name: 'Quality' }).click()
  await page.getByRole('option', { name: 'Audio only' }).click()
  await adding.getByRole('button', { name: 'Add transfer' }).click()
  await expect(adding).toHaveCount(0)
  expect(posted).toEqual([expect.objectContaining({ reference: link, resolver: 'ytdlp', settings: { ytdlp: { quality: 'audio', audioFile: 'original', playlist: 'false' } } })])
})

test('a link that may be a web page can be looked at for videos, and is the page itself where there are none', async ({ page }) => {
  const posted = await takeAdded<{ reference: string; resolver?: string; settings?: unknown }>(page)
  const inspected: Inspect[] = []
  await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: jobs }))
  await page.route('**/api/v1/jobs/inspect', (route) => {
    const asked = route.request().postDataJSON() as Inspect
    inspected.push(asked)
    if (asked.resolver !== 'ytdlp') return route.fulfill({ json: { resolver: 'naqel', view: null } })
    return asked.reference.includes('plain')
      ? route.fulfill({ status: 400, json: { code: 'UnsupportedLink', detail: 'Unsupported URL' } })
      : route.fulfill({ json: { resolver: 'ytdlp', view: inspectVideo(false) } })
  })
  const story = 'https://news.example.test/a-story'
  const plain = 'https://plain.example.test/about.html'
  const file = 'https://example.test/file.iso'
  await page.goto('/transfers')
  const adding = newOf(page)
  await pasteLinks(page, story, plain, file)
  await sendTo(page, /downloads/)

  // Each that may be a page says so, and not the file; nothing looks at them until it's asked to
  const card = (link: string) => itemIn(page, link)
  await expect(card(story)).toContainText('This link appears to be a web page. Only the page itself will be downloaded.')
  await expect(adding.getByTestId('offer')).toHaveCount(2)
  await expect(card(file).getByTestId('offer')).toHaveCount(0)
  expect(inspected.every((asked) => asked.resolver === undefined)).toBe(true)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-web-page.png` })

  await card(story).getByRole('button', { name: 'Search for videos with yt-dlp' }).click()
  await expect(card(story)).toContainText('Me at the zoo')
  await card(plain).getByRole('button', { name: 'Search for videos with yt-dlp' }).click()
  await expect(card(plain)).toContainText('No results from yt-dlp: Unsupported URL')
  // The page itself after all, and the video again
  await card(story).getByRole('button', { name: 'Download web page' }).click()
  await expect(card(story)).toContainText('This link appears to be a web page.')
  await card(story).getByRole('button', { name: 'Search for videos with yt-dlp' }).click()
  await expect(card(story).getByRole('combobox', { name: 'Quality' })).toBeVisible()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-web-page-found.png` })

  await adding.getByRole('button', { name: 'Add 3 transfers' }).click()
  await expect(adding).toHaveCount(0)
  expect(posted.map(({ reference, resolver }) => [reference, resolver])).toEqual([[story, 'ytdlp'], [plain, undefined], [file, undefined]])
  expect(posted[0]!.settings).toHaveProperty('ytdlp')
})

test('a link alone can go to another resolver than the others, and a torrent to Real-Debrid once it is chosen', async ({ page }) => {
  const posted = await takeAdded<{ reference: string; resolver?: string; settings?: unknown }>(page)
  const inspected: Inspect[] = []
  await page.route('**/api/v1/jobs/inspect', (route) => {
    const asked = route.request().postDataJSON() as Inspect
    inspected.push(asked)
    if (!asked.reference.startsWith('magnet:')) return route.fulfill({ json: { resolver: 'naqel', view: null } })
    if (asked.resolver !== 'real-debrid') return route.fulfill({ json: { resolver: 'bittorrent', view: null } })
    return asked.reference.includes('signed-out')
      ? route.fulfill({ status: 422, json: { code: 'SignInNeeded', detail: 'Not signed in to Real-Debrid. Sign in under Accounts', service: 'real-debrid' } })
      : route.fulfill({ json: { resolver: 'real-debrid', view: inspectAlbum() } })
  })
  const album = 'magnet:?xt=urn:btih:def&dn=album'
  const other = 'magnet:?xt=urn:btih:abc&dn=signed-out'
  const file = 'https://example.test/file.iso'
  await page.goto('/transfers')
  const adding = newOf(page)
  await pasteLinks(page, album, other, file)
  // What's uploaded goes in order, which a torrent is slower with
  const inOrder = 'BitTorrent downloads files sequentially to this destination, which may be slower.'
  await sendTo(page, 'Upload link…')
  await expect(adding.getByTestId('new-to-field')).toContainText(`${inOrder} Seeding isn't available after the upload.`)
  await sendTo(page, /downloads/)
  await expect(adding.getByTestId('new-to-field')).not.toContainText(inOrder)
  await adding.getByTestId('new-more').click()
  await adding.getByTestId('resolver').click()
  await expect(page.getByRole('option')).toHaveText(['Automatic', 'BitTorrent', 'yt-dlp', 'Real-Debrid', 'Direct'])
  await page.keyboard.press('Escape')
  // A choice for each that several take, none for the file
  const card = (link: string) => itemIn(page, link)
  await expect(adding.getByTestId('link-resolver')).toHaveCount(2)
  await expect(card(file).getByTestId('link-resolver')).toHaveCount(0)
  await expect(card(album).getByRole('combobox', { name: 'Resolver' })).toContainText('BitTorrent')
  await expect(card(album).getByRole('combobox', { name: 'Pace' })).toBeVisible()
  await card(album).getByRole('combobox', { name: 'Resolver' }).click()
  await expect(page.getByRole('option')).toHaveText(['BitTorrent', 'Real-Debrid'])
  await page.getByRole('option', { name: 'Real-Debrid' }).click()
  await expect(card(album)).toContainText('Album')
  await expect(card(album).getByRole('combobox', { name: 'Pace' })).toHaveCount(0)
  await card(album).getByRole('region', { name: 'Files' }).getByRole('checkbox', { name: 'cover.jpg' }).click()
  await settled(page)
  await page.screenshot({ path: `${screenshots}/new-link-resolver.png` })

  // Where it needs an account it says so, and stays the one chosen until another is
  await card(other).getByRole('combobox', { name: 'Resolver' }).click()
  await page.getByRole('option', { name: 'Real-Debrid' }).click()
  await expect(card(other).getByRole('alert')).toHaveText('Not signed in to Real-Debrid. Sign in under Accounts')
  await expect(card(other).getByRole('button', { name: 'Sign in' })).toBeVisible()
  await expect(card(other).getByRole('combobox', { name: 'Resolver' })).toContainText('Real-Debrid')
  await card(other).getByRole('combobox', { name: 'Resolver' }).click()
  await page.getByRole('option', { name: 'BitTorrent' }).click()
  await expect(card(other).getByRole('alert')).toHaveCount(0)

  await adding.getByRole('button', { name: 'Add 3 transfers' }).click()
  await expect(adding).toHaveCount(0)
  expect(posted.map(({ reference, resolver }) => [reference, resolver])).toEqual([[album, 'real-debrid'], [other, 'bittorrent'], [file, undefined]])
  expect(posted[0]!.settings).toEqual({ 'real-debrid': { files: '0,1' } })
})

test('a transfer says which resolver it has, and one that failed starts over with another once it is chosen', async ({ page }) => {
  const error = { kind: 'NotFound', message: "The file isn't available through Real-Debrid", isTransient: false, retryDelay: null, key: null, arguments: {} }
  const refused = job('r1', 'Failed', 'magnet:?xt=urn:btih:abc&dn=film', 'film.mkv', 0, null, 0, { resolver: 'real-debrid', error })
  await page.route('**/api/v1/jobs', (route) => route.fulfill({ json: [refused] }))
  const chosen: unknown[] = []
  await page.route('**/api/v1/jobs/r1/resolver', (route) => {
    chosen.push(route.request().postDataJSON())
    return route.fulfill({ status: 204 })
  })
  await page.goto('/transfers')
  await page.locator('[data-job="r1"]').getByRole('button', { name: 'film.mkv', exact: true }).click()
  const details = page.getByTestId('details')
  await expect(details.getByTestId('resolver')).toHaveText('Real-Debrid')
  await expect(details.getByTestId('engine')).toHaveText('Direct')
  await settled(page)
  await page.screenshot({ path: `${screenshots}/transfer-other-resolver.png` })
  await details.getByRole('button', { name: 'Retry with BitTorrent' }).click()
  await expect.poll(() => chosen).toEqual([{ resolver: 'bittorrent' }])
})

test("what an engine says about itself is on its plugin's row, and Direct, Naqel's own, says nothing", async ({ page }) => {
  await page.goto('/settings/plugins')
  const bittorrent = page.getByTestId('plugins').locator('[data-plugin="Naqel.Plugin.BitTorrent"]')
  await expect(bittorrent.getByTestId('plugin-status')).toHaveText('Port 6881 · DHT nodes 212')
  await expect(page.getByTestId('plugin-status')).toHaveCount(1)
  await settled(page)
  await page.screenshot({ path: `${screenshots}/plugin-status.png` })
})

// What the plugins say comes in the UI's language from their catalogs, which the server serves; Naqel's own
// engine and kind of storage from the UI's
test.describe('in German', () => {
  test.use({ locale: 'de-DE' })

  test("an engine's facts and its plugin's settings are in German, and Direct is Direkt", async ({ page }) => {
    await page.goto('/transfers')
    await expect(page.locator('[data-job="t1"]')).toContainText('Seeds 4 · Peers 12 · Verhältnis 0,42')
    await page.locator('[data-job="h1"]').getByRole('button', { name: 'file.iso', exact: true }).click()
    await expect(page.getByTestId('details')).toContainText('Direkt')
    await page.keyboard.press('Escape')
    // A transfer's own settings in its plugin's words
    await page.locator('[data-job="v1"]').getByRole('button', { name: 'Me at the zoo.webm', exact: true }).click()
    await expect(page.getByTestId('details')).toContainText('Qualität')
    await expect(page.getByTestId('details')).toContainText('Untertitel')
    await page.keyboard.press('Escape')

    await page.goto('/settings/plugins')
    const bittorrent = page.getByTestId('plugins').locator('[data-plugin="Naqel.Plugin.BitTorrent"]')
    await expect(bittorrent.getByTestId('plugin-status')).toHaveText('Port 6881 · DHT-Knoten 212')
    await expect(bittorrent).toContainText('Lädt Magnet-Links und Torrent-Dateien über BitTorrent herunter')
    await bittorrent.getByRole('link', { name: 'Einstellungen' }).click()
    const panel = page.getByTestId('plugin-settings')
    await expect(panel.getByText('Seeding-Verhältnis')).toBeVisible()
    await expect(page.locator('.page-header')).toContainText('Lädt Magnet-Links und Torrent-Dateien')
    await expect(panel.getByText('Lokale Peer-Erkennung')).toBeVisible()
    await settled(page)
    await page.screenshot({ path: `${screenshots}/plugin-settings-german.png` })

    await page.goto('/locations')
    await expect(page.locator('[data-location="downloads"]')).toContainText('Pfad')
  })

  test("a link's fields are in German too where its engine answers before the plugins' translations are here, keeping what was chosen", async ({ page }) => {
    let translate = () => {}
    const held = new Promise<void>((resolve) => (translate = resolve))
    await page.route('**/api/v1/plugins/translations/de', async (route) => {
      await held
      await route.continue()
    })
    await page.route('**/api/v1/jobs/inspect', (route) => route.fulfill({ json: { resolver: 'ytdlp', view: inspectVideo(false) } }))
    await page.goto(`/transfers?add=${encodeURIComponent('https://www.youtube.com/watch?v=one')}`)
    const card = itemIn(page)
    await card.getByRole('combobox', { name: 'Quality' }).click()
    await page.getByRole('option', { name: /^720p/ }).click()
    translate()
    await expect(card.getByRole('combobox', { name: 'Qualität' })).toContainText('720p')
    await expect(card).toContainText('Untertitel')
    await expect(card).toContainText('Ganze Playlist')
  })
})
