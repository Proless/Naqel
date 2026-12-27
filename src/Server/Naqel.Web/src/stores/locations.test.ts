import { createPinia, setActivePinia } from 'pinia'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { JobInfo } from '../api/client'
import { DETAILS_FOR, useLocations } from './locations'

// The server, as far as the locations need it: what it lists, and how often it was asked how much room each has
const server = vi.hoisted(() => ({ locations: [] as object[], asked: [] as string[], fails: false }))
vi.mock('../api/client', async (original) => ({
  ...(await original<typeof import('../api/client')>()),
  api: {
    GET: async (path: string, options?: { params: { path: { name: string } } }) => {
      if (path === '/api/v1/locations') return { data: server.locations }
      if (path === '/api/v1/storage-kinds') return { data: [] }
      server.asked.push(options!.params.path.name)
      if (server.fails) throw new Error('unreachable')
      return { data: { available: 10 * server.asked.length, total: 100 } }
    },
    DELETE: async () => ({}),
    POST: async () => ({ data: { written: true } }),
  },
}))

const location = (name: string, settings = {}, available = true) => ({ name, kind: 'folder', settings, available })
const completed = (destination: string, reference = 'https://example.test/a', move = false) =>
  ({ type: 'job', time: '', kind: 'Completed', job: { id: 'a', reference, destination, move } as JobInfo }) as const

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
