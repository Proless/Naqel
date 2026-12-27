import type { JobInfo, JobState } from '../api/client'
import { lacksDevice } from './format'
import { siteOf } from './jobs'

/** What the transfers are grouped by: whether they need the user, are running, wait for their turn, or are over. */
export type Group = 'attention' | 'in-progress' | 'queue' | 'completed'

/** The groups, in the order the page shows them. */
export const groups: readonly Group[] = ['attention', 'in-progress', 'queue', 'completed']

const byState: Record<JobState, Group> = {
  AwaitingResponse: 'attention',
  Failed: 'attention',
  Preparing: 'in-progress',
  Checking: 'in-progress',
  Transferring: 'in-progress',
  Saving: 'in-progress',
  Finishing: 'in-progress',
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
export const groupOf = (job: Pick<JobInfo, 'state' | 'waitsUntil' | 'error'>): Group => (lacksDevice(job) ? 'attention' : byState[job.state])

/** Some transfers by their groups, each group in the order they came. */
export function byGroup(jobs: Iterable<JobInfo>): Record<Group, JobInfo[]> {
  const result: Record<Group, JobInfo[]> = { attention: [], 'in-progress': [], queue: [], completed: [] }
  for (const job of jobs) {
    result[groupOf(job)].push(job)
  }
  return result
}

/** From how many transfers that failed alike their rows are combined into one; two rows say more by their names. */
export const COMBINED_FROM = 3

/** What one row of the transfers that need attention is about: a transfer, or several that failed alike. */
export interface AttentionItem {
  key: string
  jobs: JobInfo[]
}

/**
 * The rows of the transfers that need attention: one for each, but one together for those that failed at the same site for
 * the same reason, such as forty downloads a site refuses, where the first of them was.
 */
export function attentionItems(jobs: readonly JobInfo[]): AttentionItem[] {
  const alike = new Map<string, JobInfo[]>()
  for (const job of jobs) {
    const key = failureKey(job)
    if (key === null) continue
    const others = alike.get(key)
    if (others) others.push(job)
    else alike.set(key, [job])
  }
  const items: AttentionItem[] = []
  const combined = new Set<string>()
  for (const job of jobs) {
    const key = failureKey(job)
    const together = key === null ? undefined : alike.get(key)
    if (key === null || !together || together.length < COMBINED_FROM) {
      items.push({ key: job.id, jobs: [job] })
    } else if (!combined.has(key)) {
      combined.add(key)
      items.push({ key, jobs: together })
    }
  }
  return items
}

/** Why a transfer needs attention, as an icon: it waits for a response, wants an account, has no room, or failed otherwise. */
export function attentionIcon(job: Pick<JobInfo, 'state' | 'error'>): string {
  if (job.state === 'AwaitingResponse') return 'i-lucide-message-circle-question'
  switch (job.error?.kind) {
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
function failureKey(job: JobInfo): string | null {
  if (job.state !== 'Failed') return null
  const { kind, key, message } = job.error ?? { kind: 'Unknown', key: null, message: '' }
  return ['failed', siteOf(job), kind, ...(kind === 'Unknown' ? [key ?? message] : [])].join('\n')
}
