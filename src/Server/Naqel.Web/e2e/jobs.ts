/** Jobs in every state, as the server lists them, for the gallery of rows. */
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
    data: {},
    settings: {},
    added: new Date(Date.now() - 3_600_000).toISOString(),
    completed: null,
    error: null,
    ...extra,
  }
}

// Made for each test, so "3 minutes ago" is three minutes before the test, however long the tests before it took
export const galleryJobs = (now = Date.now()) => [
  job('g1', 'Transferring', 'https://releases.ubuntu.com/24.04.1/ubuntu-24.04.1-desktop-amd64.iso', 'ubuntu-24.04.1-desktop-amd64.iso', 1.2e9, 5.8e9, 12.4e6),
  job('g2', 'Transferring', 'https://download.blender.org/release/blender-4.3-linux-x64.tar.xz', 'blender-4.3-linux-x64.tar.xz', 214e6, 336e6, 4.4e6),
  job('g3', 'Preparing', 'https://cdn.example.org/stream/live-capture-without-a-length.ts', 'live-capture-without-a-length.ts', 0, null),
  job('g4', 'Queued', 'https://data.example.org/dataset-2026-q3.parquet', 'dataset-2026-q3.parquet', 0, 820e6),
  job('g10', 'Queued', 'https://files.example.net/file/holiday-photos.zip', 'holiday-photos.zip', 90e6, 740e6, 0, {
    waitsUntil: new Date(now + 25 * 60_000).toISOString(),
    error: { kind: 'QuotaExceeded', message: "This host's limit is reached.", isTransient: true, retryDelay: '00:25:00', key: null, arguments: {} },
  }),
  job('g5', 'AwaitingResponse', 'https://files.example.net/protected/report.pdf', 'report.pdf', 0, 12e6),
  job('g6', 'Paused', 'https://media.example.org/conference-talk-recording.mp4', 'conference-talk-recording.mp4', 412e6, 980e6),
  job('g7', 'Completed', 'location://inbox/hello.bin', 'hello.bin', 2e6, 2e6, 0, { completed: new Date(now - 180_000).toISOString() }),
  job('g8', 'Failed', 'https://downloads.example.com/firmware-v2.8.1.zip', 'firmware-v2.8.1.zip', 37e6, 100e6, 0, {
    error: { kind: 'Http', message: 'The server refused the request (403). Check the account for this site, then retry.', isTransient: false },
  }),
  job('g9', 'Transferring', 'https://archive.example.org/a-very-long-name-for-a-backup-of-the-whole-photo-library-2019-to-2026-part2.zip', 'a-very-long-name-for-a-backup-of-the-whole-photo-library-2019-to-2026-part2.zip', 3e9, 4e9, 30e6),
]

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
