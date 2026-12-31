import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { NaqelError, type TransferInfo } from '../api/client'
import { entriesOf, type DeviceRange } from '../lib/device-files'
import { useDeviceFiles } from './device-files'
import { useTransfers } from './transfers'

// The server, as far as these files go: what it's sent, and what it asks for next
const server = vi.hoisted(() => ({ calls: [] as { path: string; body: unknown; offset?: number }[], ask: [] as unknown[], onSend: (): Error | null => null }))
vi.mock('../api/client', async (original) => {
  type Options = { body?: { ids: string[]; isLeaving: boolean; files: { path: string }[] }; params?: { path: { file: number }; query: { offset: number } }; signal?: AbortSignal }
  return {
    ...(await original<typeof import('../api/client')>()),
    api: {
      async POST(path: string, { body, signal }: Options) {
        const what = path.replace('/api/v1/device-files', '')
        if (what === '/next') {
          if (body!.isLeaving) server.calls.push({ path: 'leaving', body: body!.ids })
          const range = server.ask.shift()
          if (range) return { data: { range, forgotten: [] } }
          // Nothing more to ask for, until it's asked anew
          return new Promise((_, reject) => signal?.addEventListener('abort', () => reject(new Error('aborted'))))
        }
        server.calls.push({ path: what, body })
        return { data: body?.files?.map((file, i) => ({ id: `00000000000${i}`, name: file.path, link: `location://device-00000000000${i}/${file.path}`, files: [file] })) }
      },
      async PUT(path: string, { body, params }: Options) {
        server.calls.push({ path, body, offset: params!.query.offset })
        const failure = server.onSend()
        if (failure) throw failure
      },
    },
  }
})

const range = (offset: number, length: number): DeviceRange => ({ id: '000000000000', file: 0, offset, length })
const entry = () => entriesOf([{ path: 'a.txt', file: new File(['0123456789'], 'a.txt') }])
const sent = () => server.calls.filter(({ offset }) => offset !== undefined).map(({ body, offset }) => [offset, (body as Blob).size])

describe('the files this page sends', () => {
  beforeEach(() => {
    server.calls = []
    server.ask = []
    server.onSend = () => null
    setActivePinia(createPinia())
  })

  it('go part by part, as the server asks for them, and no more once they are transferred', async () => {
    server.ask = [range(0, 4), range(4, 6)]
    const files = useDeviceFiles()
    expect(await files.announce(entry())).toEqual(['location://device-000000000000/a.txt'])
    await vi.waitFor(() => expect(sent()).toEqual([[0, 4], [4, 6]]))

    const transfer = { id: '1', reference: 'location://device-000000000000/a.txt', state: 'Transferring' } as unknown as TransferInfo
    useTransfers().reset([transfer])
    const closing = () => !dispatchEvent(new Event('beforeunload', { cancelable: true }))
    expect(closing()).toBe(true)
    useTransfers().reset([{ ...transfer, state: 'Completed' }])
    expect(closing()).toBe(false)
    dispatchEvent(new Event('pageshow'))
    await vi.waitFor(() => expect(files.has('000000000000')).toBe(false))
  })

  it('go in smaller parts through a proxy that takes only so much, and the rest is asked for again', async () => {
    const big = 'x'.repeat(2_000_000)
    const answers = [new NaqelError('Failed', 'Too large', 413), null]
    server.onSend = () => answers.shift()!
    server.ask = [range(0, 2_000_000)]
    const files = useDeviceFiles()
    await files.announce(entriesOf([{ path: 'a.txt', file: new File([big], 'a.txt') }]))
    await vi.waitFor(() => expect(sent()).toHaveLength(1))
    server.ask = [range(0, 2_000_000)]
    dispatchEvent(new Event('pageshow'))
    await vi.waitFor(() => expect(sent()).toHaveLength(2))
    expect(sent().map(([, size]) => size)).toEqual([2_000_000, 500_000])
  })

  it('are refused where the browser can no longer read them, not where only the connection is gone', async () => {
    server.onSend = () => new TypeError('Failed to fetch')
    server.ask = [range(0, 4)]
    const files = useDeviceFiles()
    const [first] = entry()
    await files.announce([first!])
    await vi.waitFor(() => expect(sent()).toHaveLength(1))
    expect(server.calls.some(({ path }) => path.endsWith('/refuse'))).toBe(false)

    const reading = vi.spyOn(Blob.prototype, 'arrayBuffer').mockRejectedValue(new DOMException('', 'NotReadableError'))
    server.ask = [range(0, 4)]
    dispatchEvent(new Event('pageshow'))
    await vi.waitFor(() => expect(server.calls.at(-1)?.path).toBe('/{id}/{file}/refuse'))
    reading.mockRestore()
  })

  it('are said to be gone as the page is closed', async () => {
    await useDeviceFiles().announce(entry())
    dispatchEvent(new Event('pagehide'))
    await vi.waitFor(() => expect(server.calls.at(-1)).toMatchObject({ path: 'leaving', body: ['000000000000'] }))
  })
})
