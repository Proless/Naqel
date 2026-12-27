import type { NaqelErrorCode } from '../api/client'
import type { DeviceEntry } from './device-files'
import { iconOf, type PickedItem } from './files'
import { jobName } from './format'
import { mayBePage } from './inspections'
import type { Added, NewTransfer } from './jobs'

/** Something in New to transfer: a link, or a file or folder picked in a location or on the computer. */
export interface NewItem {
  /** The link, or what a file is read by: location://… or file:… */
  reference: string
  /** The resolver whoever handed the link over wants it to go to, such as a plugin's own for what's in the user's account. */
  resolver?: string
  /** The file or folder, for one that was picked. */
  file?: PickedItem
  /** What it is on this device, for one from there; it has no `file` where a resolver opens it instead of it being transferred itself, such as a torrent file. */
  device?: DeviceEntry
  /** The resolver that can open one from this device. */
  opener?: string
  /** Why it couldn't be added, once that was tried. */
  problem?: { error: string; code?: NaqelErrorCode }
}

/** The items with more of them at the end, each once. */
export function withItems(items: readonly NewItem[], more: readonly NewItem[]): NewItem[] {
  const all = new Map(items.map((item) => [item.reference, item]))
  for (const item of more) if (!all.has(item.reference)) all.set(item.reference, item)
  return [...all.values()]
}

/**
 * What stays in New once its transfers were added, as they couldn't be, saying why: an item, being one transfer, or one for each of
 * what its link holds. A list some of whose transfers were added is replaced by those that weren't, each by its own link.
 */
export function notAdded(planned: readonly { item: NewItem; transfers: readonly NewTransfer[] }[], results: readonly Added[]): NewItem[] {
  let next = 0
  return planned.flatMap(({ item, transfers }) => {
    const failed = transfers.flatMap(({ reference }) => {
      const { error, code } = results[next++]!
      return error ? [{ reference, problem: { error, code } }] : []
    })
    return failed.length > 0 && failed.length === transfers.length ? [{ ...item, problem: failed[0]!.problem }] : failed
  })
}

/** What an item is called: a file's name, or what a link ends in, or names itself, as a magnet link does. */
export function nameOf(item: NewItem): string {
  if (item.file) return item.file.name
  try {
    const called = new URL(item.reference).protocol === 'magnet:' ? new URL(item.reference).searchParams.get('dn') : null
    return called || jobName({ reference: item.reference, progress: { files: [] } as never })
  } catch {
    return item.reference
  }
}

/** An item's icon: for what a file is, by its name, or a link's where it isn't one to a file. */
export function iconFor(item: NewItem): string {
  if (item.file) return iconOf(item.file)
  return item.reference.startsWith('magnet:') || mayBePage(item.reference) ? 'i-lucide-link' : iconOf({ name: nameOf(item), isFolder: false })
}

/** How big the items are together, or null while that isn't known of each. */
export function totalSize(sizes: readonly (number | null)[]): number | null {
  return sizes.length > 0 && sizes.every((size) => size !== null) ? sizes.reduce((sum: number, size) => sum + size!, 0) : null
}
