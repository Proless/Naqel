import type { JobInfo, JobState } from './api/client'

const units = ['B', 'KB', 'MB', 'GB', 'TB']
const oneDecimal = new Intl.NumberFormat(undefined, { maximumFractionDigits: 1 })

/** A size, such as 1.5 MB, in units of 1024, as the desktop app shows it. */
export function bytes(count: number): string {
  let value = count
  let unit = 0
  while (Math.abs(value) >= 1024 && unit < units.length - 1) {
    value /= 1024
    unit++
  }
  return unit === 0 ? `${count} B` : `${oneDecimal.format(value)} ${units[unit]}`
}

/** A speed, such as 2.3 MB/s, or empty when nothing moves. */
export function rate(bytesPerSecond: number): string {
  return bytesPerSecond <= 0 ? '' : `${bytes(Math.trunc(bytesPerSecond))}/s`
}

/** How long is left, such as 3 min 20 s, or empty when it can't be told. */
export function remaining(transferred: number, total: number | null, bytesPerSecond: number): string {
  if (total === null || bytesPerSecond <= 0 || transferred >= total) {
    return ''
  }
  const seconds = (total - transferred) / bytesPerSecond
  if (seconds >= 3600) {
    return `${Math.floor(seconds / 3600)} h ${Math.floor((seconds % 3600) / 60)} min`
  }
  if (seconds >= 60) {
    return `${Math.floor(seconds / 60)} min ${Math.floor(seconds % 60)} s`
  }
  return `${Math.max(1, Math.floor(seconds))} s`
}

/** How much of a whole moved, from 0 to 1, or 0 while the whole isn't known. */
export function fraction(transferred: number, total: number | null): number {
  return total !== null && total > 0 ? Math.min(1, transferred / total) : 0
}

/** A job's name: its one file's, or the last part of its link. */
export function jobName(job: JobInfo): string {
  const files = job.progress.files
  if (files.length === 1) {
    return files[0]!.name
  }
  try {
    const url = new URL(job.reference)
    const path = decodeURIComponent(url.pathname.replace(/\/+$/, ''))
    const name = path.slice(path.lastIndexOf('/') + 1)
    return name || url.host || job.reference
  } catch {
    return job.reference
  }
}

/** A job's state, as the UI says it. */
export function stateText(state: JobState): string {
  return state === 'NeedsAttention' ? 'Needs attention' : state
}

/** The colour of a job's state: what it means for the user. */
export function stateType(state: JobState): 'success' | 'error' | 'warning' | 'info' | 'default' {
  switch (state) {
    case 'Completed':
    case 'Seeding':
      return 'success'
    case 'Failed':
      return 'error'
    case 'NeedsAttention':
      return 'warning'
    case 'Transferring':
    case 'Preparing':
    case 'Checking':
    case 'Finishing':
      return 'info'
    default:
      return 'default'
  }
}

/** Whether a job moves bytes, or is about to. */
export function isRunning(state: JobState): boolean {
  return state === 'Preparing' || state === 'Checking' || state === 'Transferring' || state === 'NeedsAttention'
}
