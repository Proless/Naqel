import type { JobInfo, JobState, NaqelErrorCode } from '../api/client'
import type { components } from '../api/schema'
import { t } from '../i18n'
import type { NaqelEvent } from '../api/events'
import { isDone, isRunning, percent } from './format'

/** What a transfer does when a file is there already. */
export type WriteMode = components['schemas']['WriteMode']

/** What a transfer does when a file is there already, in words, as the settings and New offer it, the default first. */
export const writeModes: { value: WriteMode; readonly label: string; readonly description: string }[] = (['KeepBoth', 'Overwrite', 'Fail'] as const).map(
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
 * called until its files say, its own settings, and its resolver where it's another than the others'.
 */
export type NewTransfer = { reference: string; destination?: string; folder?: string; title?: string; settings?: ResolverSettings; resolver?: string }

/** Nothing for a transfer that was added; otherwise why it wasn't, and the error's code, such as UnsupportedLink when no plugin handles it. */
export type Added = { error?: string; code?: NaqelErrorCode }

/** Which transfers a list shows, by where they stand. */
export type JobFilter = 'all' | 'active' | 'completed' | 'failed'

export const jobFilters: readonly JobFilter[] = ['all', 'active', 'completed', 'failed']

/**
 * Which way a transfer goes: a download brings what a link names to this side, an upload sends to a link, and a copy
 * moves between this side's own places, its storage locations and, on the desktop, the computer's files.
 */
export type Direction = 'download' | 'upload' | 'copy'

export const directions: readonly Direction[] = ['download', 'upload', 'copy']

// What's on this side: a storage location, or a file of the computer Naqel runs on
const own = new Set(['location:', 'file:'])

function schemeOf(link: string): string {
  try {
    return new URL(link).protocol
  } catch {
    return ''
  }
}

/** How a way is shown: in words, and as an icon. */
export const ways: Record<Direction, { readonly label: string; icon: string }> = {
  download: { get label() { return t('directions.download') }, icon: 'i-lucide-arrow-down' },
  upload: { get label() { return t('directions.upload') }, icon: 'i-lucide-arrow-up' },
  copy: { get label() { return t('directions.copy') }, icon: 'i-lucide-copy' },
}

export function direction(job: Pick<JobInfo, 'reference' | 'destination' | 'resolver'>): Direction {
  if (!own.has(schemeOf(job.destination))) return 'upload'
  // Another resolver than Naqel's own, such as BitTorrent, gets the content elsewhere, even for a torrent file in a location
  if (!own.has(schemeOf(job.reference)) || job.resolver !== 'naqel') return 'download'
  return 'copy'
}

/** The storage locations a transfer reads from or saves to, by name. */
export function locationsOf(job: Pick<JobInfo, 'reference' | 'destination'>): string[] {
  const names = new Set<string>()
  for (const link of [job.reference, job.destination]) {
    try {
      const url = new URL(link)
      if (url.protocol === 'location:' && url.hostname) names.add(url.hostname)
    } catch {
      // Not a link; no location
    }
  }
  return [...names]
}

/** What the list of transfers shows: those in a state, going a way, and touching a location, each when it's set. */
export interface TransferFilter {
  state: JobFilter
  direction: Direction | null
  location: string | null
}

/** Whether a transfer goes the way and touches the location a filter asks for, whatever its state. */
export function goes(filter: Omit<TransferFilter, 'state'>, job: JobInfo): boolean {
  return (filter.direction === null || direction(job) === filter.direction) && (filter.location === null || locationsOf(job).includes(filter.location))
}

export function shows(filter: TransferFilter, job: JobInfo): boolean {
  return matches(filter.state, job.state) && goes(filter, job)
}

export function matches(filter: JobFilter, state: JobState): boolean {
  switch (filter) {
    case 'active':
      return !isDone(state) && state !== 'Failed'
    case 'completed':
      return isDone(state)
    case 'failed':
      return state === 'Failed'
    default:
      return true
  }
}

export function counts(jobs: Iterable<JobInfo>): Record<JobFilter, number> {
  const result: Record<JobFilter, number> = { all: 0, active: 0, completed: 0, failed: 0 }
  for (const job of jobs) {
    for (const filter of jobFilters) {
      if (matches(filter, job.state)) {
        result[filter]++
      }
    }
  }
  return result
}

/** What's moving now, for the header and the page's title: how many, how fast, and how far, where that's known. */
export interface Activity {
  running: number
  transferring: boolean
  bytesPerSecond: number
  percent: number | null
}

export function activity(jobs: Iterable<JobInfo>): Activity {
  let running = 0
  let transferring = false
  let bytesPerSecond = 0
  let transferred = 0
  let total = 0
  for (const job of jobs) {
    if (!isRunning(job.state)) {
      continue
    }
    running++
    if (job.state === 'Transferring') {
      transferring = true
      bytesPerSecond += job.progress.rate
    }
    if (job.progress.total !== null) {
      transferred += job.progress.transferred
      total += job.progress.total
    }
  }
  return { running, transferring, bytesPerSecond, percent: percent(transferred, total > 0 ? total : null) }
}

/** The size of a list's jobs together, of those whose size is known. */
export function totalSize(jobs: Iterable<JobInfo>): number {
  let size = 0
  for (const job of jobs) {
    size += job.progress.total ?? job.progress.transferred
  }
  return size
}

/** How a job event changes a list of jobs, by id. */
export function apply(byId: Map<string, JobInfo>, event: NaqelEvent): void {
  if (event.type === 'job') {
    if (event.kind === 'Removed') {
      byId.delete(event.job.id)
    } else {
      byId.set(event.job.id, event.job)
    }
  } else if (event.type === 'progress') {
    for (const { jobId, progress } of event.jobs) {
      const job = byId.get(jobId)
      if (job) {
        byId.set(jobId, { ...job, progress })
      }
    }
  }
}

/** Whether a transfer failed because its source wants an account, or refused the one it has */
export function needsSignIn(job: JobInfo): boolean {
  return job.state === 'Failed' && job.error?.kind === 'Unauthorized'
}
