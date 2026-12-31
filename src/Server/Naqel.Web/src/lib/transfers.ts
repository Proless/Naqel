import { locationTitle } from './locations'
import type { TransferInfo, NaqelErrorCode } from '../api/client'
import type { components } from '../api/schema'
import { currentLocale, t } from '../i18n'
import type { NaqelEvent } from '../api/events'
import { isOfDevice } from './device-files'
import { isMoving, isRunning, percent, progressOf } from './format'

/** What a transfer does when a file is there already. */
export type WriteMode = components['schemas']['TransferWriteMode']

/** What a transfer does when a file is there already, in words, as the settings and New offer it, the default first. */
export const writeModes: { value: WriteMode; readonly label: string; readonly description: string }[] = (['KeepBoth', 'Overwrite', 'Skip', 'SkipUnchanged', 'Fail'] as const).map(
  (value) => ({
    value,
    get label() {
      return t(`transfers.writeModes.${value}.label`)
    },
    get description() {
      return t(`transfers.writeModes.${value}.description`)
    },
  }),
)

/** A transfer's own settings for each resolver it may go to, by the resolver's name. */
export type ResolverSettings = Record<string, Record<string, string>>

/**
 * A transfer to add: what it reads, where it goes, and the folder in there where it's one of several from a list, what it's
 * called until its files say, its own settings, its resolver where it's another than the others', and whether it moves what it reads.
 */
export type NewTransfer = { source: string; destination?: string; folder?: string; title?: string; settings?: ResolverSettings; resolver?: string; move?: boolean }

/** Nothing for a transfer that was added; otherwise why it wasn't, and the error's code, such as UnsupportedLink when no plugin handles it. */
export type Added = { error?: string; code?: NaqelErrorCode }

/** What a transfer does, by its two ends, as the API says of each (its TransferType), here as an address has it. */
export type TransferType = 'download' | 'upload' | 'copy' | 'move'

export const transferTypes: readonly TransferType[] = ['download', 'upload', 'copy', 'move']

// What's on this side: a storage location, or a file of the computer Naqel runs on
const own = new Set(['location:', 'file:'])

function schemeOf(link: string): string {
  try {
    return new URL(link).protocol
  } catch {
    return ''
  }
}

/** How a type is shown: in words, and as an icon. */
export const typeLooks: Record<TransferType, { readonly label: string; icon: string }> = {
  download: { get label() { return t('types.download') }, icon: 'i-lucide-arrow-down' },
  upload: { get label() { return t('types.upload') }, icon: 'i-lucide-arrow-up' },
  copy: { get label() { return t('types.copy') }, icon: 'i-lucide-copy' },
  move: { get label() { return t('types.move') }, icon: 'i-lucide-folder-input' },
}

export const typeOf = (transfer: Pick<TransferInfo, 'type'>): TransferType => transfer.type.toLowerCase() as TransferType

/** The type a transfer will have that isn't added yet, as the server says it once it is (its TransferTypes). */
export function typeToBe(transfer: Pick<TransferInfo, 'source' | 'destination' | 'resolver' | 'move'>): TransferType {
  if (transfer.move) return 'move'
  if (isOfDevice(transfer.source) && transfer.resolver === 'naqel') return 'upload'
  // Another resolver than Naqel's own, such as BitTorrent, gets the content elsewhere, even for a torrent file in a location
  const fromHere = own.has(schemeOf(transfer.source)) && transfer.resolver === 'naqel'
  const toHere = own.has(schemeOf(transfer.destination))
  if (fromHere === toHere) return 'copy'
  return toHere ? 'download' : 'upload'
}

/** The name a file from the user's own device has in place of a location's, which none can have. */
const fromDevice = 'from-your-device'

/**
 * Where a link leads, in a few words: a site's address, a location with the folder in it, such as nas / Backups, or a
 * folder of the computer Naqel runs on; empty for one that names no place, such as a magnet link. A file's is its folder.
 */
export function placeText(link: string): string {
  return placeParts(link).join(' / ')
}

// The place itself, and the folder in it, where a location has one
function placeParts(link: string): string[] {
  let url: URL
  try {
    url = new URL(link)
  } catch {
    return []
  }
  if (isOfDevice(link)) return [t('transfers.yourDevice')]
  if (url.hostname === fromDevice) return []
  if (!own.has(url.protocol)) return url.host ? [url.host] : []
  const folder = decoded(url.pathname.slice(0, url.pathname.lastIndexOf('/')))
  // A Windows path has its drive after the slash
  if (url.protocol === 'file:') return [folder.replace(/^\/(?=[a-z]:)/i, '') || '/']
  return [locationTitle(url.hostname), ...(folder ? [folder.slice(1)] : [])]
}

function decoded(path: string): string {
  try {
    return decodeURIComponent(path)
  } catch {
    return path
  }
}

/** The site a transfer is with: where an upload goes, or where the others come from, a location by its name alone. */
export function siteOf(transfer: Pick<TransferInfo, 'source' | 'destination' | 'type'>): string {
  return placeParts(typeOf(transfer) === 'upload' ? transfer.destination : transfer.source)[0] ?? ''
}

/** The storage locations a transfer reads from or saves to, by name. */
export function locationsOf(transfer: Pick<TransferInfo, 'source' | 'destination'>): string[] {
  const names = new Set<string>()
  for (const link of [transfer.source, transfer.destination].filter((each) => !isOfDevice(each))) {
    try {
      const url = new URL(link)
      if (url.protocol === 'location:' && url.hostname) names.add(url.hostname)
    } catch {
      // Not a link; no location
    }
  }
  return [...names]
}

/** Which transfers a list shows: those of a type, those touching a location, and those with a label, each when it's set. */
export interface TransferFilter {
  type: TransferType | null
  location: string | null
  label: string | null
}

export function matches(filter: TransferFilter, transfer: TransferInfo): boolean {
  return (
    (filter.type === null || typeOf(transfer) === filter.type) &&
    (filter.location === null || locationsOf(transfer).includes(filter.location)) &&
    (filter.label === null || transfer.labels.includes(filter.label))
  )
}

/** The labels transfers have, each once, in the order of the UI's language. */
export function labelsOf(transfers: Iterable<TransferInfo>): string[] {
  const labels = new Set<string>()
  for (const transfer of transfers) for (const label of transfer.labels) labels.add(label)
  return [...labels].sort(new Intl.Collator(currentLocale(), { numeric: true }).compare)
}

/** What's moving now, for the header and the page's title: how many, how fast, and how far, where that's known. */
export interface Activity {
  running: number
  transferring: boolean
  bytesPerSecond: number
  percent: number | null
}

export function activity(transfers: Iterable<TransferInfo>): Activity {
  let running = 0
  let transferring = false
  let bytesPerSecond = 0
  let transferred = 0
  let total = 0
  for (const transfer of transfers) {
    if (!isRunning(transfer.state)) {
      continue
    }
    running++
    if (isMoving(transfer.state)) {
      transferring = true
      bytesPerSecond += transfer.progress.rate
    }
    if (transfer.progress.total !== null) {
      transferred += progressOf(transfer)
      total += transfer.progress.total
    }
  }
  return { running, transferring, bytesPerSecond, percent: percent(transferred, total > 0 ? total : null) }
}

/** What some transfers still have to move together, of those whose size is known. */
export function remainingSize(transfers: Iterable<TransferInfo>): number {
  let size = 0
  for (const { progress } of transfers) {
    if (progress.total !== null) size += Math.max(0, progress.total - progress.transferred)
  }
  return size
}

/** How a transfer event changes a list of transfers, by id. */
export function apply(byId: Map<string, TransferInfo>, event: NaqelEvent): void {
  if (event.type === 'transfer') {
    if (event.kind === 'Removed') {
      byId.delete(event.transfer.id)
    } else {
      byId.set(event.transfer.id, event.transfer)
    }
  } else if (event.type === 'progress') {
    for (const { transferId, progress } of event.transfers) {
      const transfer = byId.get(transferId)
      if (transfer) {
        byId.set(transferId, { ...transfer, progress })
      }
    }
  }
}

/**
 * What a transfer needs an account for, where it failed for want of one, or was refused with the one there is: the link it
 * downloads, or the one it uploads to; null for any other
 */
export function signInLink(transfer: TransferInfo): string | null {
  if (transfer.state !== 'Failed' || transfer.error?.kind !== 'Unauthorized') return null
  return transfer.error.side === 'Target' ? transfer.destination : transfer.source
}
