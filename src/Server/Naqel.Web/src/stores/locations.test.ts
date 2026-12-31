import { createPinia, setActivePinia } from 'pinia'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { TransferInfo } from '../api/client'
import { DETAILS_FOR, useLocations } from './locations'

// The server, as far as the locations need it: what it lists, and how often it was asked how much room each has
const server = vi.hoisted(() => ({ locations: [] as object[], asked: [] as string[], fails: false, contents: [] as object[] }))
vi.mock('../api/client', async (original) => ({
  ...(await original<typeof import('../api/client')>()),
  api: {
    GET: async (path: string, options?: { params: { path: { name: string } } }) => {
      if (path.endsWith('/content')) {
        server.contents.push(options!.params)
        return { response: new Response('zip') }
      }
      if (path === '/api/v1/locations') return { data: server.locations }
      if (path === '/api/v1/storage-kinds') return { data: [] }
      server.asked.push(options!.params.path.name)
      if (server.fails) throw new Error('unreachable')
      return { data: { available: 10 * server.asked.length, total: 100 } }
    },
    DELETE: async () => ({}),
    POST: async (path: string, options?: { body: { paths: string[] } }) => ({ data: path.endsWith('/archives') ? { id: 'abc', paths: options!.body.paths } : { written: true } }),
  },
}))

const location = (name: string, settings = {}, available = true) => ({ name, kind: 'folder', settings, available })
const completed = (destination: string, reference = 'https://example.test/a', move = false) =>
  ({ type: 'transfer', time: '', kind: 'Completed', transfer: { id: 'a', reference, destination, move } as TransferInfo }) as const

describe('what is in the locations', () => {
  it('changed where a transfer ended, and where a move took its files from', async () => {
    setActivePinia(createPinia())
    Object.assign(server, { locations: [], asked: [], fails: false })
    const locations = useLocations()
    await locations.load()
    locations.take(completed('location://nas/a/', 'location://downloads/b'))
    expect(locations.changes).toEqual({ nas: 1 })
    locations.take(completed('location://nas/a/', 'location://downloads/b', true))
    locations.take(completed('location://nas/a/', 'location://nas/b', true))
    expect(locations.changes).toEqual({ nas: 3, downloads: 1 })
  })
})

describe("what's saved on the device by the browser", () => {
  it('is a file or folder by its path, and several by the archive the server keeps of them', async () => {
    setActivePinia(createPinia())
    const locations = useLocations()
    const saved: (string | null)[] = []
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      saved.push(this.getAttribute('href'))
    })
    await locations.saveToDevice('nas', ['a & b/50%.txt'])
    await locations.saveToDevice('nas', ['a', 'b.txt'])
    expect(saved).toEqual(['/api/v1/locations/nas/content?path=a%20%26%20b%2F50%25.txt', '/api/v1/locations/nas/archives/abc/content'])
    expect(server.contents).toEqual([{ path: { name: 'nas' }, query: { path: 'a & b/50%.txt' } }, { path: { name: 'nas', archiveId: 'abc' } }])
    vi.restoreAllMocks()
  })
})

describe('how much room the locations have', () => {
  beforeEach(() => {
    vi.useFakeTimers()
    setActivePinia(createPinia())
    Object.assign(server, { locations: [location('downloads'), location('nas'), location('gone', {}, false)], asked: [], fails: false })
  })
  afterEach(() => vi.useRealTimers())

  it('is asked as they are listed, of those that can be reached, and not again within five minutes', async () => {
    const locations = useLocations()
    await locations.load()
    await vi.advanceTimersByTimeAsync(0)
    expect(server.asked).toEqual(['downloads', 'nas'])
    expect(locations.details.downloads?.available).toBe(10)

    await locations.load()
    expect(server.asked).toHaveLength(2)

    await vi.advanceTimersByTimeAsync(DETAILS_FOR)
    await locations.load()
    expect(server.asked).toEqual(['downloads', 'nas', 'downloads', 'nas'])
  })

  it('is asked once more after transfers saved something there, however many did, when the five minutes are over', async () => {
    const locations = useLocations()
    await locations.load()
    await vi.advanceTimersByTimeAsync(60_000)

    for (let i = 0; i < 20; i++) locations.take(completed('location://nas/Backups/'))
    locations.take(completed('https://dav.example.test/'))
    await vi.advanceTimersByTimeAsync(DETAILS_FOR - 61_000)
    expect(server.asked).toHaveLength(2)
    await vi.advanceTimersByTimeAsync(2_000)
    expect(server.asked).toEqual(['downloads', 'nas', 'nas'])
    await vi.advanceTimersByTimeAsync(3 * DETAILS_FOR)
    expect(server.asked).toHaveLength(3)
  })

  it('is asked at once where it changed much: other settings, an empty trash, or a test', async () => {
    const locations = useLocations()
    await locations.load()
    server.locations = [location('downloads'), location('nas', { path: '/elsewhere' })]
    await locations.load()
    expect(server.asked).toEqual(['downloads', 'nas', 'nas'])

    await locations.emptyTrash('downloads')
    expect(server.asked).toEqual(['downloads', 'nas', 'nas', 'downloads'])
    await locations.test('nas')
    expect(server.asked).toEqual(['downloads', 'nas', 'nas', 'downloads', 'nas'])
  })

  it('is no longer shown once a storage stops saying it', async () => {
    const locations = useLocations()
    await locations.load()
    await vi.advanceTimersByTimeAsync(0)
    server.fails = true
    await locations.test('nas')
    await vi.advanceTimersByTimeAsync(0)
    expect(Object.keys(locations.details)).toEqual(['downloads'])
  })

  it('is asked again with the next list where a storage could not say', async () => {
    server.fails = true
    const locations = useLocations()
    await locations.load()
    await vi.advanceTimersByTimeAsync(0)
    expect(locations.details).toEqual({})
    server.fails = false
    await locations.load()
    await vi.advanceTimersByTimeAsync(0)
    expect(server.asked).toHaveLength(4)
    expect(locations.details.nas?.total).toBe(100)
  })
})
