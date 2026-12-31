import { defineStore } from 'pinia'
import { shallowReactive } from 'vue'
import { api, dataOf, NaqelError } from '../api/client'
import { announcementOf, deviceIdOf, sameFiles, type DeviceEntry, type DeviceRange } from '../lib/device-files'
import { isDone } from '../lib/format'
import { useServer } from './server'
import { useTransfers } from './transfers'

// How long a question to the server may stay without an answer, which comes after 25 seconds at most
const LONGEST_ANSWER = 45_000
const LONGEST_WAIT = 10_000
// The least sent at once to a proxy that takes only so much
const LEAST = 256_000

/**
 * The files of this device its transfers read, which only this page can send: it asks the server which part is wanted next and
 * sends that, for as long as it's open. A page that was closed or loaded again has none of them, until they're chosen again.
 */
export const useDeviceFiles = defineStore('device-files', () => {
  const store = useTransfers()
  const server = useServer()

  // By the id they were announced with, each in the order the server knows them by
  const all = shallowReactive(new Map<string, File[]>())
  const sending = new Map<string, DeviceRange>()
  let asking: AbortController | undefined
  let following = false
  let most = Infinity

  // What this page is to the server, which then knows what it was asked for but never got
  const senderId = Math.random().toString(36).slice(2)

  const keyOf = ({ id, file, offset }: DeviceRange) => `${id}/${file}/${offset}`
  const bodyOf = (isLeaving = false) => ({ ids: [...all.keys()], sending: [...sending.values()], senderId, isLeaving })

  /** Asks for as long as there's something to send, and goes on by itself after the connection was lost. */
  async function follow(): Promise<void> {
    if (following) return
    following = true
    let wait = 1000
    while (all.size > 0) {
      const question = (asking = new AbortController())
      const late = setTimeout(() => question.abort(), LONGEST_ANSWER)
      try {
        // After signing out elsewhere it goes on once the user is back
        if (server.access?.allowed === false) throw new Error('Signed out')
        const { range, forgotten } = dataOf(await api.POST('/api/v1/device-files/next', { body: bodyOf(), signal: question.signal }))
        wait = 1000
        forgotten.forEach((id) => all.delete(id))
        if (range && all.has(range.id)) void send(range)
      } catch {
        if (!question.signal.aborted) {
          await new Promise((resolve) => setTimeout(resolve, wait))
          wait = Math.min(wait * 2, LONGEST_WAIT)
        }
      } finally {
        clearTimeout(late)
      }
      forgetDone()
    }
    following = false
  }

  // What's transferred isn't asked for anymore
  function forgetDone(): void {
    for (const transfer of store.all) {
      const id = deviceIdOf(transfer.reference)
      if (id && isDone(transfer.state)) all.delete(id)
    }
  }

  async function send(range: DeviceRange): Promise<void> {
    const { id, file: index, offset, length } = range
    const file = all.get(id)![index]!
    const part = file.slice(offset, offset + Math.min(length, most))
    sending.set(keyOf(range), range)
    try {
      await api.PUT('/api/v1/device-files/{id}/{file}', {
        params: { path: { id, file: index }, query: { offset } },
        // The part as it is, which the description can only call a stream
        body: part as never,
        bodySerializer: (body) => body as unknown as Blob,
        headers: { 'Content-Type': 'application/octet-stream' },
      })
    } catch (failure) {
      // What it lacks is asked for again; a proxy that takes only so much gets less at once from now on
      if (failure instanceof NaqelError && failure.status === 413 && part.size > LEAST) most = Math.max(LEAST, part.size / 4)
      else if (!(failure instanceof NaqelError) && !(await canRead(part))) await refuse(range)
      // Not at once, as that may fail the same way
      else await new Promise((resolve) => setTimeout(resolve, 1000))
    } finally {
      sending.delete(keyOf(range))
      asking?.abort()
    }
  }

  // A browser reads a file no more once it was changed, moved or deleted
  const canRead = (part: Blob): Promise<boolean> =>
    part.slice(0, 1).arrayBuffer().then(
      () => true,
      () => false,
    )
  const refuse = ({ id, file }: DeviceRange) => api.POST('/api/v1/device-files/{id}/{file}/refuse', { params: { path: { id, file } } }).catch(() => undefined)

  function serve(id: string, files: File[]): void {
    all.set(id, files)
    asking?.abort()
    void follow()
  }

  /** Whether one of this page's files isn't transferred yet, which closing it would interrupt. */
  const isNeeded = () => all.size > 0 && store.all.some((transfer) => !isDone(transfer.state) && transfer.state !== 'Failed' && all.has(deviceIdOf(transfer.reference) ?? ''))

  addEventListener('beforeunload', (event) => {
    if (isNeeded()) event.preventDefault()
  })
  // The transfers wait at once then, and go on where the page is only put aside and comes back
  addEventListener('pagehide', () => {
    if (all.size > 0) void api.POST('/api/v1/device-files/next', { body: bodyOf(true), keepalive: true }).catch(() => undefined)
  })
  addEventListener('pageshow', () => asking?.abort())

  return {
    /** Whether this page has the files announced with an id */
    has: (id: string): boolean => all.has(id),
    /** Announces entries and sends them from now on; says the link of each to add a transfer for, in their order. */
    async announce(entries: readonly DeviceEntry[], signal?: AbortSignal): Promise<string[]> {
      const links = new Map<DeviceEntry, string>()
      // Those of the same name in requests of their own, as that would be one path twice
      for (let left = [...entries]; left.length > 0; left = left.filter((entry) => !links.has(entry))) {
        const together = new Map(left.map((entry) => [entry.name, entry]))
        const files = [...together.values()].flatMap(announcementOf)
        for (const announced of dataOf(await api.POST('/api/v1/device-files', { body: { files }, signal }))) {
          const entry = together.get(announced.name)!
          links.set(entry, announced.link)
          serve(announced.id, entry.files.map(({ file }) => file))
        }
      }
      return entries.map((entry) => links.get(entry)!)
    },
    /** Goes on sending what was announced before, chosen again; says whether it's the same. */
    async goOn(id: string, entry: DeviceEntry | undefined): Promise<boolean> {
      const files = sameFiles(dataOf(await api.GET('/api/v1/device-files/{id}', { params: { path: { id } } })), entry)
      if (files) serve(id, files)
      return files !== null
    },
    /** Stops sending what no transfer was added for */
    forget: (link: string): void => void all.delete(deviceIdOf(link) ?? ''),
    /** Stops sending anything, such as before signing out */
    async stop(): Promise<void> {
      if (all.size === 0) return
      const body = bodyOf(true)
      all.clear()
      asking?.abort()
      await api.POST('/api/v1/device-files/next', { body }).catch(() => undefined)
    },
  }
})
