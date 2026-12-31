import type { TransferInfo, TransferStatus } from '../api/client'
import { t } from '../i18n'
import { transferName, isHeld } from './format'
import type { Group } from './groups'

/** Whether a transfer can be paused now, as on the desktop. */
export function canPause(state: TransferStatus): boolean {
  return !(state === 'Paused' || state === 'Completed' || state === 'Seeding' || state === 'Failed')
}

/** Whether a transfer can be resumed, or tried again when it failed. */
export function canResume(state: TransferStatus): boolean {
  return state === 'Paused' || state === 'Failed'
}

/** Whether a transfer can be made to go on, also one that waits to be tried again, for its location or for a file, which is then tried now. */
export function canContinue(transfer: TransferInfo): boolean {
  return canResume(transfer.state) || transfer.waitsUntil != null || isHeld(transfer)
}

/** The links in what was pasted, typed or dropped: one or more, split by lines or spaces, each once. */
export function parseLinks(text: string): { links: string[]; invalid: string[] } {
  const links: string[] = []
  const invalid: string[] = []
  for (const word of text.split(/\s+/).map((part) => part.trim()).filter(Boolean)) {
    // A link has a scheme, such as https:, magnet: or location:
    if (/^[a-z][a-z0-9+.-]*:\S+$/i.test(word) && !links.includes(word)) {
      links.push(word)
    } else if (!/^[a-z][a-z0-9+.-]*:\S+$/i.test(word)) {
      invalid.push(word)
    }
  }
  return { links, invalid }
}

export type TransferSort = 'default' | 'newest' | 'oldest' | 'name' | 'size'

export const transferSorts: { value: TransferSort; readonly label: string }[] = [
  { value: 'default', get label() { return t('transfers.sorts.default') } },
  { value: 'newest', get label() { return t('transfers.sorts.newest') } },
  { value: 'oldest', get label() { return t('transfers.sorts.oldest') } },
  { value: 'name', get label() { return t('transfers.sorts.name') } },
  { value: 'size', get label() { return t('transfers.sorts.size') } },
]

const collator = new Intl.Collator(undefined, { numeric: true, sensitivity: 'base' })

// When a transfer completed, or was added, as the server writes it: times written alike are in order as their text is
const when = (transfer: TransferInfo) => transfer.completed ?? transfer.added ?? ''
const order = (a: string, b: string) => (a < b ? -1 : a > b ? 1 : 0)

/** The transfers whose name or link has the search in it. */
export function search(transfers: TransferInfo[], text: string): TransferInfo[] {
  const needle = text.trim().toLocaleLowerCase()
  return needle ? transfers.filter((transfer) => transferName(transfer).toLocaleLowerCase().includes(needle) || transfer.reference.toLocaleLowerCase().includes(needle)) : transfers
}

/**
 * The transfers of a group, given as they were added, in the order asked for. By default the next to start is the queue's first, and
 * the newest every other group's.
 */
export function arrange(transfers: readonly TransferInfo[], group: Group, sort: TransferSort): TransferInfo[] {
  const found = [...transfers]
  if (sort === 'default' && group === 'queue') return found
  const size = (transfer: TransferInfo) => transfer.progress.total ?? transfer.progress.transferred
  switch (sort) {
    case 'oldest':
      return found.sort((a, b) => order(when(a), when(b)))
    case 'name':
      return found.sort((a, b) => collator.compare(transferName(a), transferName(b)))
    case 'size':
      return found.sort((a, b) => size(b) - size(a))
    default:
      return found.reverse().sort((a, b) => order(when(b), when(a)))
  }
}
