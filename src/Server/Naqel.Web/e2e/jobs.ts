/** Transfers in every state and of every type, as the server lists them, for the gallery of rows. */
const file = (name: string, length: number | null, transferred: number) => ({
  path: '',
  name,
  length,
  transferred,
  done: length !== null && transferred >= length,
  parts: [],
})

export function job(id: string, state: string, reference: string, name: string, transferred: number, total: number | null, rate = 0, extra = {}) {
  return {
    id,
    reference,
    destination: 'location://downloads/',
    engine: 'naqel',
    resolver: 'naqel',
    state,
    progress: { state, transferred, total, rate, contentComplete: false, files: [file(name, total, transferred)], error: null, facts: [] },
    limits: { maxBytesPerSecond: 0, maxConnections: 4 },
    labels: [],
    addedBy: null,
    byRules: false,
    continuedAs: [],
    continuedFrom: null,
    followUpProblem: null,
    settings: {},
    writeMode: 'KeepBoth',
    added: new Date(Date.now() - 3_600_000).toISOString(),
    completed: null,
    error: null,
    ...extra,
  }
}

const failure = (kind: string, message: string) => ({ error: { kind, message, isTransient: false, retryDelay: null, key: null, arguments: {} } })

/** Its one file in parts of the same size, each so far. */
const inParts = (name: string, total: number, ...transferred: number[]) => {
  const length = total / transferred.length
  const parts = transferred.map((each, i) => ({ start: i * length, length, transferred: each, state: each >= length ? 'Done' : each > 0 ? 'Running' : 'Waiting' }))
  return [{ ...file(name, total, transferred.reduce((sum, each) => sum + each, 0)), parts }]
}
const withParts = (it: ReturnType<typeof job>, ...transferred: number[]) => ({ ...it, progress: { ...it.progress, files: inParts(it.progress.files[0]!.name, it.progress.total!, ...transferred) } })

// Made for each test, so "3 minutes ago" is three minutes before the test, however long the tests before it took
export const galleryJobs = (now = Date.now()) => [
  withParts(job('g1', 'Transferring', 'https://releases.ubuntu.com/24.04.1/ubuntu-24.04.1-desktop-amd64.iso', 'ubuntu-24.04.1-desktop-amd64.iso', 1.2e9, 5.8e9, 12.4e6), 7.25e8, 2.1e8, 1.55e8, 1.1e8, 0, 0, 0, 0),
  job('g2', 'Transferring', 'location://nas/Projects/quarterly-report.zip', 'quarterly-report.zip', 214e6, 336e6, 4.4e6, { destination: 'https://dav.example.net/backups/' }),
  job('g3', 'Preparing', 'https://cdn.example.org/stream/live-capture-without-a-length.ts', 'live-capture-without-a-length.ts', 0, null),
  job('g4', 'Queued', 'https://data.example.org/dataset-2026-q3.parquet', 'dataset-2026-q3.parquet', 0, 820e6),
  job('g10', 'Queued', 'https://files.example.net/file/holiday-photos.zip', 'holiday-photos.zip', 90e6, 740e6, 0, {
    waitsUntil: new Date(now + 25 * 60_000).toISOString(),
    ...failure('QuotaExceeded', "This host's limit is reached."),
  }),
  job('g12', 'Queued', 'https://media.example.org/season-1.zip', 'season-1.zip', 0, null, 0, {
    destination: 'location://nas/',
    error: {
      kind: 'Network',
      message: "Location Films is unavailable: 10.0.0.2:/films isn't mounted",
      isTransient: true,
      retryDelay: null,
      key: 'naqel.locations.missing',
      arguments: { backend: '10.0.0.2:/films', name: 'Films' },
    },
  }),
  job('g5', 'AwaitingResponse', 'https://files.example.net/protected/report.pdf', 'report.pdf', 0, 12e6),
  job('g6', 'Paused', 'https://media.example.org/conference-talk-recording.mp4', 'conference-talk-recording.mp4', 412e6, 980e6),
  job('g7', 'Completed', 'location://inbox/hello.bin', 'hello.bin', 2e6, 2e6, 0, { completed: new Date(now - 180_000).toISOString() }),
  job('g11', 'Seeding', 'magnet:?xt=urn:btih:abc&dn=field-recordings', 'field-recordings', 1.4e9, 1.4e9, 0, { engine: 'bittorrent', resolver: 'bittorrent', completed: new Date(now - 3_600_000).toISOString() }),
  job('g8', 'Failed', 'https://downloads.example.com/firmware-v2.8.1.zip', 'firmware-v2.8.1.zip', 37e6, 100e6, 0, failure('NotFound', 'The server has no such file (404).')),
  ...['chapter-01.pdf', 'chapter-02.pdf', 'chapter-03.pdf', 'chapter-04.pdf'].map((name, i) =>
    job(`f${i + 1}`, 'Failed', `https://books.example.org/${name}`, name, 0, null, 0, failure('RateLimited', 'The server refused the request (429). Too many downloads at once.')),
  ),
  job('g9', 'Transferring', 'https://archive.example.org/a-very-long-name-for-a-backup-of-the-whole-photo-library-2019-to-2026-part2.zip', 'a-very-long-name-for-a-backup-of-the-whole-photo-library-2019-to-2026-part2.zip', 3e9, 4e9, 30e6),
]

/** How fast it all went over the last five minutes, as the server keeps it: from two minutes in, with a drop on the way. */
export const speeds = (now = Date.now()) =>
  Array.from({ length: 90 }, (_, i) => ({ time: new Date(now - (90 - i) * 2_000).toISOString(), bytesPerSecond: i > 30 && i < 36 ? 6e6 : 24e6 + i * 2.6e5 + (i % 7) * 9e5 }))

/** Far more transfers than the page shows of each group: the first of them, and how many there are. */
export const manyJobs = (now = Date.now()) => [
  ...Array.from({ length: 14 }, (_, i) => job(`r${i}`, 'Transferring', `https://releases.example.org/image-${i}.iso`, `image-${i}.iso`, (i + 1) * 60e6, 1e9, 3e6 + i * 1e5)),
  ...Array.from({ length: 40 }, (_, i) => job(`q${i}`, 'Queued', `https://data.example.org/part-${i}.parquet`, `part-${i}.parquet`, 0, 250e6)),
  ...Array.from({ length: 26 }, (_, i) => job(`f${i}`, 'Failed', `https://books.example.org/book-${i}.epub`, `book-${i}.epub`, 0, 4e6, 0, failure('RateLimited', `The server refused book-${i}.epub (429).`))),
  ...Array.from({ length: 60 }, (_, i) => job(`c${i}`, 'Completed', `https://media.example.org/song-${i}.flac`, `song-${i}.flac`, 30e6, 30e6, 0, { completed: new Date(now - i * 60_000).toISOString() })),
]

/** As many transfers in the queue as asked for, for a list of thousands. */
export const queuedJobs = (count: number) =>
  Array.from({ length: count }, (_, i) => job(`q${i}`, i % 50 === 7 ? 'Paused' : 'Queued', `https://data.example.org/part-${i}.parquet`, `part-${i}.parquet`, i % 50 === 7 ? 105e6 : 0, 250e6))

/** Takes what New adds in the server's place, saying of each that it was added, or `error`; what was sent goes in the list it answers. */
export async function takeAdded<T = unknown>(page: import('@playwright/test').Page, error: { code: string; message: string } | null = null): Promise<T[]> {
  const taken: T[] = []
  await page.route('**/api/v1/jobs/batch', (route) => {
    const sent = route.request().postDataJSON() as T[]
    taken.push(...sent)
    return route.fulfill({ json: sent.map(() => ({ job: null, error })) })
  })
  return taken
}
