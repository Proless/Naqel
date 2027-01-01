import { t } from '../i18n'
import type { components } from './schema'

/**
 * The desktop app the page runs in, when it does: its window's web view gives the page invokeCSharpAction
 * to send it messages, and the app answers, and hands over links from another start of Naqel, by calling
 * window.naqelHost. Each call has an id its answer comes back with. A server's page in the window may only ask it to save files of
 * the server on the computer (saveToDevice) to show the computer's transfers that do (showTransfers), and to open the app's own settings (showSettings). In a browser, there's no host, and none of this is offered.
 */

/** A folder of the computer the desktop app runs on, as the user picked it, and as transfers save to it. */
export interface PickedFolder {
  path: string
  uri: string
}

/** A file of the computer the desktop app runs on, as the user picked it, and as transfers read it. */
export interface PickedFile {
  path: string
  name: string
  uri: string
}

/** The desktop app's own options, which belong to the computer rather than to Naqel. */
export interface DesktopOptions {
  canStartWithSystem: boolean
  startsWithSystem: boolean
  canOpenTorrents: boolean
  opensTorrents: boolean
}

/** A file or folder of a location to save on the computer the desktop app runs on. */
export interface SavedItem {
  path: string
  isFolder: boolean
}

/** What became of the items to save: why each can't be, or null for one that's on its way, and whether the computer's transfers show them. */
export interface SaveAnswer {
  errors: (components['schemas']['NaqelError'] | null)[]
  showsTransfers: boolean
}

export type DesktopOption = 'startsWithSystem' | 'opensTorrents'

/** What the app calls on the page. */
export interface HostListener {
  answer(id: number, result: unknown, error: string | null): void
  links(links: string[]): void
}

declare global {
  interface Window {
    invokeCSharpAction?: (message: unknown) => void
    naqelHost?: HostListener
  }
}

const pending = new Map<number, { resolve: (value: unknown) => void; reject: (error: Error) => void }>()
const linkListeners = new Set<(links: string[]) => void>()
let nextId = 1

/** Whether the page runs in the desktop app's window, which it can ask for what only the app can do. */
export function hostAvailable(): boolean {
  return typeof window.invokeCSharpAction === 'function'
}

// What the app calls, there before it's asked anything
function listen(): void {
  window.naqelHost ??= {
    answer(id, result, error) {
      const waiting = pending.get(id)
      pending.delete(id)
      if (error) waiting?.reject(new Error(error))
      else waiting?.resolve(result)
    },
    links(links) {
      linkListeners.forEach((listener) => listener(links))
    },
  }
}

function call<T>(name: string, args: Record<string, unknown> = {}): Promise<T> {
  if (!hostAvailable()) {
    return Promise.reject(new Error(t('errors.desktopOnly')))
  }
  listen()
  const id = nextId++
  return new Promise<T>((resolve, reject) => {
    pending.set(id, { resolve: resolve as (value: unknown) => void, reject })
    window.invokeCSharpAction!({ id, call: name, ...args })
  })
}

/**
 * Listens for the app, and tells it the page is ready, so it hands over the links it has. The web view gives the page
 * invokeCSharpAction as it loads, so this waits for it a little, and gives up after the given time.
 */
export async function connectHost(waitMs = 3000): Promise<boolean> {
  listen()
  for (const until = Date.now() + waitMs; !hostAvailable() && Date.now() < until; ) {
    await new Promise((resolve) => setTimeout(resolve, 50))
  }
  if (!hostAvailable()) return false
  window.invokeCSharpAction!({ call: 'ready' })
  return true
}

export const host = {
  /** Lets the user pick a folder of the computer; null when they didn't. */
  pickFolder: (title: string) => call<PickedFolder | null>('pickFolder', { title }),
  /** Lets the user pick files of the computer; none when they didn't. */
  pickFiles: (title: string) => call<PickedFile[]>('pickFiles', { title }),
  /**
   * On a server's page: has the user pick a folder of the computer, and saves files and folders of one of the server's locations there, as
   * transfers of the computer's where it has a Naqel of its own. Null when no folder was picked.
   */
  saveToDevice: (location: string, items: SavedItem[]) => call<SaveAnswer | null>('saveToDevice', { location, items }),
  /** On a server's page: shows the computer's transfers in its place, where it has any (showsTransfers). */
  showTransfers: () => call<null>('showTransfers'),
  /** On a server's page: whether the app's own settings are opened from it, as the computer has no page of its own with them. */
  offersSettings: () => call<boolean>('offersSettings'),
  /** On a server's page: opens the app's own settings in its place. The page learns nothing of them. */
  showSettings: () => call<null>('showSettings'),
  /** Uses only servers from now on, without the computer's own Naqel; the app restarts for it. */
  useOnlyServers: () => call<null>('useOnlyServers'),
  options: () => call<DesktopOptions>('desktopOptions'),
  /** Switches an option; answers with the options as the system has them now. */
  setOption: (option: DesktopOption, value: boolean) => call<DesktopOptions>('setDesktopOption', { option, value }),
  /** Calls back with links another start of Naqel was given, such as a magnet link the system opened Naqel with. */
  onLinks(listener: (links: string[]) => void): () => void {
    linkListeners.add(listener)
    return () => linkListeners.delete(listener)
  },
}
