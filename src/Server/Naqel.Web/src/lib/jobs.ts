import type { JobInfo, JobState } from '../api/client'
import type { NaqelEvent } from '../api/events'
import { isDone, isRunning, percent } from './format'

/** Which downloads a list shows, as the desktop app's side bar does. */
export type JobFilter = 'all' | 'active' | 'completed' | 'failed'

export const jobFilters: readonly JobFilter[] = ['all', 'active', 'completed', 'failed']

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

/** How a job event changes a list of jobs, by id; what the toasts say comes from outcome. */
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

/** A job that just ended, as the user should hear about it, or null. */
export function outcome(event: NaqelEvent): { job: JobInfo; failed: boolean } | null {
  if (event.type !== 'job') {
    return null
  }
  if (event.kind === 'Completed') {
    return { job: event.job, failed: false }
  }
  if (event.kind === 'Failed') {
    return { job: event.job, failed: true }
  }
  return null
}
