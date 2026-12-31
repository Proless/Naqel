import type { TransferInfo } from '../api/client'
import { t } from '../i18n'
import { destinationIn, placeOf } from './destinations'
import { transferName } from './format'
import type { NewTransfer } from './transfers'

/** A name in a folder, as a path; in the location itself for none. */
export const pathIn = (folder: string, name: string) => [folder, name].filter(Boolean).join('/')

/** The folder something is in, empty for the location itself. */
export const folderOf = (path: string) => path.slice(0, Math.max(0, path.lastIndexOf('/')))

// What a file is, by its extension, for its icon
const kinds: Record<string, string> = {
  'i-lucide-file-video': 'avi m2ts m4v mkv mov mp4 mpeg mpg ts webm wmv',
  'i-lucide-file-audio': 'aac flac m4a mp3 ogg opus wav wma',
  'i-lucide-file-image': 'avif bmp gif heic jpeg jpg png svg tif tiff webp',
  'i-lucide-file-archive': '7z bz2 gz iso rar tar tgz xz zip zst',
  'i-lucide-file-text': 'csv doc docx epub md odt pdf rtf txt xls xlsx',
}

/** The icon of something in a location: a folder's, or one for what a file is. */
export function iconOf(item: { name: string; isFolder: boolean }): string {
  if (item.isFolder) return 'i-lucide-folder'
  const extension = item.name.includes('.') ? item.name.split('.').pop()!.toLowerCase() : ''
  return Object.entries(kinds).find(([, extensions]) => extensions.split(' ').includes(extension))?.[0] ?? 'i-lucide-file'
}

/** A file or folder picked to upload or copy: of a storage location, or of the computer the desktop app runs on. */
export interface PickedItem {
  name: string
  /** How a transfer reads it: location://… or file:… */
  uri: string
  isFolder: boolean
  /** How big it is in bytes, or null for a folder, or where that isn't known. */
  size: number | null
}

/** Something in a location: its path there, and the link a transfer reads it by. */
type Item = { name: string; path: string; uri: string; isFolder: boolean }

/** Why things of a location can't be copied or moved to a folder, of it or another; null where they can. */
export function whyNotInto(items: readonly Item[], from: string, to: { location: string; folder: string }, move: boolean): string | null {
  if (from !== to.location) return null
  const itself = items.find((item) => item.isFolder && (to.folder === item.path || to.folder.startsWith(`${item.path}/`)))
  if (itself) return move ? t('files.moveIntoItself', { name: itself.name }) : t('files.copyIntoItself', { name: itself.name })
  const there = move ? items.find((item) => folderOf(item.path) === to.folder) : undefined
  return there ? t('files.alreadyHere', { name: there.name }) : null
}

/**
 * The transfers that copy or move things of a location to a folder, one for each, a folder into one of its name, by Naqel's own engine, as another
 * would open a file such as a torrent file. A folder copied to where it is gets a number, where a file does as it's written: `there` is what's in it.
 */
export function transfersInto(items: readonly Item[], from: string, to: { location: string; folder: string }, move: boolean, there: readonly { name: string }[]): NewTransfer[] {
  const taken = new Set(there.map(({ name }) => name.toLowerCase()))
  const free = (name: string): string => {
    let numbered = name
    for (let number = 1; taken.has(numbered.toLowerCase()); number++) numbered = `${name} (${number})`
    return numbered
  }
  return items.map((item) => ({
    source: item.uri,
    destination: destinationIn(to.location, to.folder),
    folder: item.isFolder ? (from === to.location && folderOf(item.path) === to.folder ? free(item.name) : item.name) : undefined,
    resolver: 'naqel',
    move,
  }))
}

/** The first transfer that seeds a file among things of a location, such as before they're moved; null for none. */
export function seedingAmong(transfers: Iterable<TransferInfo>, location: string, items: readonly Item[]): TransferInfo | null {
  for (const transfer of transfers) {
    const place = transfer.state === 'Seeding' ? placeOf(transfer.destination) : null
    if (place?.name !== location) continue
    const paths = transfer.progress.files.map((file) => pathIn(place.folder, file.path || file.name))
    if (paths.some((path) => items.some((item) => path === item.path || path.startsWith(`${item.path}/`)))) return transfer
  }
  return null
}

// Where a file is as its transfer shows it: a link into a location, or a path, on Windows with its own slashes
const shownPath = (shown: string): string => placeOf(shown)?.folder ?? shown.replaceAll('\\', '/')

/**
 * The first transfer not yet completed that uses something among things of a location: that saves in it, has saved a file there, or
 * reads it. The server doesn't move those; it knows more, such as names a transfer's other files take, so it may still refuse others.
 */
export function usingAmong(transfers: Iterable<TransferInfo>, location: string, items: readonly Item[]): TransferInfo | null {
  const has = (path: string) => items.some((item) => path === item.path || path.startsWith(`${item.path}/`))
  for (const transfer of transfers) {
    // One that waits to seed again, as after a restart, was completed before
    const completed = transfer.state === 'Completed' || transfer.state === 'Seeding' || (transfer.state === 'Paused' && transfer.progress.contentComplete) || (transfer.state === 'Queued' && transfer.completed)
    if (completed) continue
    const from = placeOf(transfer.source)
    if (from?.name === location && (has(from.folder) || !from.folder || items.some((item) => item.path.startsWith(`${from.folder}/`)))) return transfer
    const to = placeOf(transfer.destination)
    if (to?.name !== location) continue
    if (has(to.folder)) return transfer
    // Only what's there already, by the name it got, as another file may have the one it was to get
    const saved = transfer.progress.files.filter((file) => file.done && !file.skipped && file.location).map((file) => ({ path: pathIn(to.folder, file.path || file.name), shown: shownPath(file.location!) }))
    if (saved.some(({ path, shown }) => (shown === path || shown.endsWith(`/${path}`)) && has(path))) return transfer
  }
  return null
}

/** A link to a folder of a location or of the computer, which is transferred with all that's in it, into one of its name; null for any other. */
export function folderOfLink(link: string): PickedItem | null {
  if (!/^(file|location):/i.test(link) || !link.endsWith('/') || !URL.canParse(link)) return null
  // Not just the location's name
  if (new URL(link).pathname === '/') return null
  return { name: transferName({ source: link, progress: { files: [] } as never }), uri: link, isFolder: true, size: null }
}

/**
 * A link typed to upload to, as a folder: absolute, not one of this side's own places, ending with a slash. An error
 * says what's wrong with it otherwise.
 */
export function uploadLink(text: string): { link: string } | { error: string } {
  const trimmed = text.trim()
  if (!trimmed) return { error: t('transfers.uploadLink.empty') }
  let url: URL
  try {
    url = new URL(trimmed)
  } catch {
    return { error: t('transfers.uploadLink.notALink', { text: trimmed }) }
  }
  if (url.protocol === 'location:' || url.protocol === 'file:') return { error: t('transfers.uploadLink.notHere') }
  if (!url.hostname) return { error: t('transfers.uploadLink.noServer', { text: trimmed }) }
  return { link: trimmed.endsWith('/') ? trimmed : `${trimmed}/` }
}
