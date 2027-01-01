import { createPinia, setActivePinia } from 'pinia'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { useDesktop } from '../stores/desktop'
import { useServer } from '../stores/server'
import { useSaveToDevice } from './useSaveToDevice'

type Notice = { title: string; description?: string; color: string; actions?: { label: string; onClick: () => void }[] }
// What the user was told, where the page went, and what the server was asked for
const seen = vi.hoisted(() => ({ notices: [] as Notice[], went: [] as string[], asked: [] as unknown[], refused: null as string | null }))
vi.mock('@nuxt/ui/composables', () => ({ useToast: () => ({ add: (notice: Notice) => seen.notices.push(notice) }) }))
vi.mock('vue-router', () => ({ useRouter: () => ({ push: (to: string) => seen.went.push(to) }) }))
vi.mock('../stores/locations', () => ({ useLocations: () => ({ saveToDevice: async (name: string, paths: string[]) => void seen.asked.push([name, paths]) }) }))
vi.mock('../stores/transfers', () => ({
  useTransfers: () => ({
    addAll: async (transfers: { source: string }[]) => {
      seen.asked.push(transfers)
      return transfers.map(({ source }) => (seen.refused && source.endsWith(seen.refused) ? { error: 'Refused' } : {}))
    },
  }),
}))

const film = { name: 'New', path: 'films/New', isFolder: true, uri: 'location://media/films/New/' }
const note = { name: 'note.txt', path: 'films/note.txt', isFolder: false, uri: 'location://media/films/note.txt' }

/** The page: the desktop app's own, or a server's, in the app's window or a browser. */
function page(desktop: boolean, app?: (message: { id: number; call: string }) => unknown): { call: string }[] {
  useServer().access = { passwordSet: false, allowed: true, desktop } as never
  const messages: { call: string }[] = []
  if (app) {
    window.invokeCSharpAction = (sent) => {
      const message = sent as { id: number; call: string }
      messages.push(message)
      setTimeout(() => window.naqelHost?.answer(message.id, app(message), null))
    }
  }
  return messages
}

describe('saving on the device', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    Object.assign(seen, { notices: [], went: [], asked: [], refused: null })
  })
  afterEach(() => {
    delete window.invokeCSharpAction
    delete window.naqelHost
  })

  it('leaves it to the browser, whose downloads show it', async () => {
    page(false)
    const { available, save } = useSaveToDevice()
    expect(available.value).toBe(true)
    expect(await save('media', [film, note])).toBe(true)
    expect(seen.asked).toEqual([['media', ['films/New', 'films/note.txt']]])
    expect(seen.notices).toEqual([])
  })

  it("copies them to the folder picked, as the app's own transfers, in its own page", async () => {
    const folder = { path: '/home/sam/Films', uri: 'file:///home/sam/Films/' }
    const messages = page(true, () => folder)
    const { available, save } = useSaveToDevice()
    expect(available.value).toBe(false)
    useDesktop().available = true
    expect(available.value).toBe(true)
    seen.refused = 'note.txt'

    expect(await save('media', [film, note])).toBe(true)
    expect(messages).toMatchObject([{ call: 'pickFolder', title: 'Save 2 files and folders to…' }])
    expect(seen.asked).toEqual([
      [
        { source: film.uri, destination: folder.uri, folder: 'New', resolver: 'naqel' },
        { source: note.uri, destination: folder.uri, folder: undefined, resolver: 'naqel' },
      ],
    ])
    expect(seen.notices.map(({ title, description }) => [title, description])).toEqual([["Couldn't save note.txt", 'Refused'], ['Saving New to this device', undefined]])
    seen.notices[1]!.actions![0]!.onClick()
    expect(seen.went).toEqual(['/transfers'])
  })

  it("asks the app for them on a server's page in its window, and says nothing when no folder was picked", async () => {
    let answer: unknown = null
    const messages = page(false, () => answer)
    const { save } = useSaveToDevice()
    expect(await save('media', [film, note])).toBe(false)
    expect(seen.notices).toEqual([])

    answer = { errors: [null, { code: 'InvalidArgument', message: 'No such location', key: null, arguments: {} }], showsTransfers: true }
    expect(await save('media', [film, note])).toBe(true)
    expect(messages[1]).toMatchObject({ call: 'saveToDevice', location: 'media', items: [{ path: film.path, isFolder: true }, { path: note.path, isFolder: false }] })
    expect(seen.asked).toEqual([])
    expect(seen.notices.map(({ title, description }) => [title, description])).toEqual([["Couldn't save note.txt", 'No such location'], ['Saving New to this device', undefined]])
    seen.notices[1]!.actions![0]!.onClick()
    expect(messages[2]).toMatchObject({ call: 'showTransfers' })
  })

  it('offers no transfers to show where the computer has none', async () => {
    page(false, () => ({ errors: [null], showsTransfers: false }))
    expect(await useSaveToDevice().save('media', [note])).toBe(true)
    expect(seen.notices.map(({ title, actions }) => [title, actions])).toEqual([['Saving note.txt to this device', undefined]])
  })
})
