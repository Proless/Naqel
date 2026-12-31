import type { TransferInfo, TransferStatus } from '../api/client'
import { lacksDevice } from './format'
import { siteOf } from './transfers'

/** What the transfers are grouped by: whether they need the user, are running, wait for their turn, or are over. */
export type Group = 'attention' | 'in-progress' | 'queue' | 'completed'

/** The groups, in the order the page shows them. */
export const groups: readonly Group[] = ['attention', 'in-progress', 'queue', 'completed']

const byState: Record<TransferStatus, Group> = {
  AwaitingResponse: 'attention',
  Failed: 'attention',
  Preparing: 'in-progress',
  Checking: 'in-progress',
  Transferring: 'in-progress',
  Saving: 'in-progress',
  Queued: 'queue',
  Paused: 'queue',
  Completed: 'completed',
  // Its content is all there; that it's shared on is in its row
  Seeding: 'completed',
}

/** How a group is shown: its icon, and the colour of its heading, plain for what's over. */
export const groupLooks: Record<Group, { icon: string; tone?: 'danger' | 'accent' | 'info' }> = {
  attention: { icon: 'i-lucide-bell', tone: 'danger' },
  'in-progress': { icon: 'i-lucide-arrow-down-up', tone: 'accent' },
  queue: { icon: 'i-lucide-clock', tone: 'info' },
  completed: { icon: 'i-lucide-check' },
}

/** The group a transfer is in: by its state, but one that waits for the user's device needs the user, who has the files. */
export const groupOf = (transfer: Pick<TransferInfo, 'state' | 'waitsUntil' | 'error'>): Group => (lacksDevice(transfer) ? 'attention' : byState[transfer.state])

/** Some transfers by their groups, each group in the order they came. */
export function byGroup(transfers: Iterable<TransferInfo>): Record<Group, TransferInfo[]> {
  const result: Record<Group, TransferInfo[]> = { attention: [], 'in-progress': [], queue: [], completed: [] }
  for (const transfer of transfers) {
    result[groupOf(transfer)].push(transfer)
  }
  return result
}

/** From how many transfers that failed alike their rows are combined into one; two rows say more by their names. */
export const COMBINED_FROM = 3

/** What one row of the transfers that need attention is about: a transfer, or several that failed alike. */
export interface AttentionItem {
  key: string
  transfers: TransferInfo[]
}

/**
 * The rows of the transfers that need attention: one for each, but one together for those that failed at the same site for
 * the same reason, such as forty downloads a site refuses, where the first of them was.
 */
export function attentionItems(transfers: readonly TransferInfo[]): AttentionItem[] {
  const alike = new Map<string, TransferInfo[]>()
  for (const transfer of transfers) {
    const key = failureKey(transfer)
    if (key === null) continue
    const others = alike.get(key)
    if (others) others.push(transfer)
    else alike.set(key, [transfer])
  }
  const items: AttentionItem[] = []
  const combined = new Set<string>()
  for (const transfer of transfers) {
    const key = failureKey(transfer)
    const together = key === null ? undefined : alike.get(key)
    if (key === null || !together || together.length < COMBINED_FROM) {
      items.push({ key: transfer.id, transfers: [transfer] })
    } else if (!combined.has(key)) {
      combined.add(key)
      items.push({ key, transfers: together })
    }
  }
  return items
}

/** Why a transfer needs attention, as an icon: it waits for a response, wants an account, has no room, or failed otherwise. */
export function attentionIcon(transfer: Pick<TransferInfo, 'state' | 'error'>): string {
  if (transfer.state === 'AwaitingResponse') return 'i-lucide-message-circle-question'
  switch (transfer.error?.kind) {
    case 'Unauthorized':
    case 'AccessDenied':
      return 'i-lucide-key-round'
    case 'InsufficientStorage':
      return 'i-lucide-hard-drive'
    case 'Network':
    case 'Timeout':
      return 'i-lucide-unplug'
    default:
      return 'i-lucide-circle-alert'
  }
}

// The site and the reason, by its kind, as its words may name the file; one of no known kind is told by its words
function failureKey(transfer: TransferInfo): string | null {
  if (transfer.state !== 'Failed') return null
  const { kind, key, message } = transfer.error ?? { kind: 'Unknown', key: null, message: '' }
  return ['failed', siteOf(transfer), kind, ...(kind === 'Unknown' ? [key ?? message] : [])].join('\n')
}
