import type { TransferInfo, TransferStatus } from '../api/client'
import { currentLocale, t } from '../i18n'

const units = ['B', 'KB', 'MB', 'GB', 'TB'] as const

// Intl's formats in the UI's language, made once for each
const formats = new Map<string, { relative: Intl.RelativeTimeFormat; absolute: Intl.DateTimeFormat; count: Intl.NumberFormat }>()
function formatsNow() {
  const locale = currentLocale()
  let made = formats.get(locale)
  if (!made) {
    made = {
      relative: new Intl.RelativeTimeFormat(locale, { numeric: 'auto' }),
      absolute: new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeStyle: 'short' }),
      count: new Intl.NumberFormat(locale, { maximumFractionDigits: 0 }),
    }
    formats.set(locale, made)
  }
  return made
}

/** How many, such as 2,048. */
export function count(many: number): string {
  return formatsNow().count.format(many)
}

/** A size in decimal units, such as 1.5 MB, as the desktop app shows it too. */
export function bytes(size: number): string {
  if (!Number.isFinite(size) || size < 0) {
    return t('units.B', { value: 0 })
  }
  let value = size
  let unit = 0
  while (value >= 1000 && unit < units.length - 1) {
    value /= 1000
    unit++
  }
  return t(`units.${units[unit]}`, { value: unit === 0 ? Math.trunc(size) : value })
}

/** A speed, such as 2.3 MB/s, or empty when nothing moves. */
export function rate(bytesPerSecond: number): string {
  return bytesPerSecond > 0 ? t('units.perSecond', { size: bytes(bytesPerSecond) }) : ''
}

/** An amount as its number and what follows it, so its unit can be drawn smaller: ['12.4', 'MB/s']. */
export function amountParts(amount: string): [number: string, unit: string] {
  const at = amount.search(/[^\d.,\u2068\u2069]/)
  return at < 0 ? [amount, ''] : [amount.slice(0, at), amount.slice(at).trim()]
}

/** How long is left, such as 3 min 20 s, or empty when it can't be told. */
export function remaining(transferred: number, total: number | null, bytesPerSecond: number): string {
  if (total === null || bytesPerSecond <= 0 || transferred >= total) {
    return ''
  }
  return duration((total - transferred) / bytesPerSecond)
}

/** How long something takes or lasts, such as 3 min 20 s. */
export function duration(seconds: number): string {
  if (seconds >= 3600) {
    return t('duration.hours', { hours: Math.floor(seconds / 3600), minutes: Math.floor((seconds % 3600) / 60) })
  }
  if (seconds >= 60) {
    return t('duration.minutes', { minutes: Math.floor(seconds / 60), seconds: Math.floor(seconds % 60) })
  }
  return t('duration.seconds', { seconds: Math.max(1, Math.floor(seconds)) })
}

/**
 * A share from 0 to 100 as its number and its percent sign, in the order the UI's language writes them, so the sign
 * can be drawn smaller: [{ text: '75', sign: false }, { text: '%', sign: true }]. A space between them is the sign's.
 */
export function percentParts(share: number): { text: string; sign: boolean }[] {
  const parts = new Intl.NumberFormat(currentLocale(), { style: 'percent', maximumFractionDigits: 0 }).formatToParts(Math.floor(share) / 100)
  return parts.map((part) => ({ text: part.value, sign: part.type === 'percentSign' || part.type === 'literal' }))
}

/** A share from 0 to 100, kept inside that range. */
export function clampPercent(value: number): number {
  return Number.isFinite(value) ? Math.min(100, Math.max(0, value)) : 0
}

/** How much of a whole moved, from 0 to 100, or null while the whole isn't known. */
export function percent(transferred: number, total: number | null): number | null {
  return total !== null && total > 0 ? clampPercent((transferred / total) * 100) : null
}

/**
 * How many bytes of a transfer are done: those moved, or, while what an engine made is put where the transfer goes, or what's
 * saved is read back and compared, those saved or compared.
 */
export function progressOf({ state, progress }: Pick<TransferInfo, 'state' | 'progress'>): number {
  return (state === 'Checking' ? progress.checked : state === 'Saving' ? progress.saved : null) ?? progress.transferred
}

/** A time as "3 minutes ago", for the tooltip of which absoluteTime gives the exact time. */
export function relativeTime(date: Date, now = new Date()): string {
  const { relative } = formatsNow()
  const seconds = Math.round((date.getTime() - now.getTime()) / 1000)
  const size = Math.abs(seconds)
  if (size < 60) {
    return relative.format(seconds, 'second')
  }
  if (size < 3600) {
    return relative.format(Math.round(seconds / 60), 'minute')
  }
  if (size < 86400) {
    return relative.format(Math.round(seconds / 3600), 'hour')
  }
  return relative.format(Math.round(seconds / 86400), 'day')
}

export function absoluteTime(date: Date): string {
  return formatsNow().absolute.format(date)
}

/**
 * A name in two, for a row that shortens the first where it has no room for both, so the end of a long one, with its
 * extension, stays: very-long-na… and -part2.zip. It comes apart only between words, as letters may be written joined.
 */
export function nameParts(name: string): [string, string] {
  const end = name.slice(-16)
  const at = name.length > 24 ? end.search(/[\s._-]/) : -1
  return at < 0 ? [name, ''] : [name.slice(0, name.length - end.length + at), end.slice(at)]
}

/** Whether a link is a magnet link, which is long and says nothing to a reader. */
export const isMagnet = (link: string): boolean => /^magnet:/i.test(link)

/** A magnet link in a few words: what it is, and the start of the torrent's hash, which tells it from others. */
export function magnetText(link: string): string {
  const hash = /[?&]xt(?:\.\d+)?=urn:bt[im]h:([^&]+)/i.exec(link)?.[1]
  return hash ? t('transfers.magnetLinkOf', { hash: hash.slice(0, 8).toUpperCase() }) : t('transfers.magnetLink')
}

/**
 * A transfer's name: its one file's, or what its engine learned it's called, such as a torrent's name, or the folder all its files
 * are in, such as a playlist's, or what it was called as it was added, such as a playlist's video, or what its link says: a
 * magnet link's own name, or the last part of another.
 */
export function transferName(transfer: Pick<TransferInfo, 'reference' | 'progress'> & Partial<Pick<TransferInfo, 'title'>>): string {
  const files = transfer.progress.files
  if (files.length === 1) {
    return files[0]!.name
  }
  if (transfer.progress.title) {
    return transfer.progress.title
  }
  const folders = new Set(files.map((file) => (file.path.includes('/') ? file.path.slice(0, file.path.indexOf('/')) : '')))
  const [folder] = folders
  if (folders.size === 1 && folder) {
    return folder
  }
  if (transfer.title) {
    return transfer.title
  }
  try {
    const url = new URL(transfer.reference)
    if (isMagnet(transfer.reference)) {
      return url.searchParams.get('dn')?.trim() || magnetText(transfer.reference)
    }
    const path = decodeURIComponent(url.pathname.replace(/\/+$/, ''))
    const name = path.slice(path.lastIndexOf('/') + 1)
    return name || url.host || transfer.reference
  } catch {
    return transfer.reference
  }
}

/** A transfer's state, as the UI says it. */
export function stateText(state: TransferStatus): string {
  return t(`states.${state}`)
}

/** When a transfer that was asked to come back later is tried again, or null for one that isn't waiting for a time. */
export function waitsUntil(transfer: Pick<TransferInfo, 'waitsUntil'>): Date | null {
  return transfer.waitsUntil ? new Date(transfer.waitsUntil) : null
}

/**
 * Whether a transfer waits in the queue for as long as it takes: for what its location or the work folder is on, such as a share
 * that isn't mounted, for a file another writes, or for room.
 */
export function isHeld(transfer: Pick<TransferInfo, 'state' | 'waitsUntil' | 'error'>): boolean {
  return transfer.state === 'Queued' && transfer.error != null && !transfer.waitsUntil
}

/** Whether a transfer waits for files of the user's device while no page or app that has them is open: only the user can bring them back. */
export function lacksDevice(transfer: Pick<TransferInfo, 'state' | 'waitsUntil' | 'error'>): boolean {
  return isHeld(transfer) && transfer.error?.key?.endsWith('.absent') === true
}

/** What a transfer that waits for as long as it takes waits for, in a few words; its error says it in full. */
export function waitsForText({ error }: Pick<TransferInfo, 'error'>): string {
  const name = error?.arguments?.name
  if (name) return t('transfers.row.waitsFor', { name })
  if (error?.key?.endsWith('.absent')) return t('transfers.row.waitsForDevice')
  return error?.key?.endsWith('.full') ? t('transfers.row.waitsForSpace') : t('transfers.row.waitsForWorkFolder')
}

/** Where a transfer stands, as the UI says it: its state, or that it waits, to be tried again, or for something it needs. */
export function statusText(transfer: Pick<TransferInfo, 'state' | 'waitsUntil' | 'error'>): string {
  return waitsUntil(transfer) || isHeld(transfer) ? t('states.Waiting') : stateText(transfer.state)
}

export type Tone = 'neutral' | 'accent' | 'success' | 'warning' | 'danger'

/** The colour of a transfer's state: what it means for the user, never decoration. */
export function stateTone(state: TransferStatus): Tone {
  switch (state) {
    case 'Transferring':
    case 'Preparing':
    case 'Checking':
    case 'Saving':
      return 'accent'
    case 'Completed':
    case 'Seeding':
      return 'success'
    case 'Failed':
      return 'danger'
    case 'AwaitingResponse':
      return 'warning'
    default:
      return 'neutral'
  }
}

/** Whether a transfer is under way: finding out what to move, moving it, or putting it in its place. */
export function isRunning(state: TransferStatus): boolean {
  return state === 'Preparing' || state === 'Checking' || isMoving(state)
}

/** Whether a transfer's content is on its way, from where it is or from where its engine made it, at a speed. */
export function isMoving(state: TransferStatus): boolean {
  return state === 'Transferring' || state === 'Saving'
}

/** Whether a transfer's content is all there. */
export function isDone(state: TransferStatus): boolean {
  return state === 'Completed' || state === 'Seeding'
}
