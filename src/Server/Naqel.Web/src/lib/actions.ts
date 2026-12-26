import type { JobInfo, JobState } from '../api/client'
import { t } from '../i18n'
import { jobName, waitsForStorage } from './format'
import type { Group } from './groups'

/** Whether a job can be paused now, as on the desktop. */
export function canPause(state: JobState): boolean {
  return !(state === 'Paused' || state === 'Completed' || state === 'Seeding' || state === 'Failed' || state === 'Finishing')
}

/** Whether a job can be resumed, or tried again when it failed. */
export function canResume(state: JobState): boolean {
  return state === 'Paused' || state === 'Failed'
}

/** Whether a job can be made to go on, also one that waits to be tried again, or for its location, which is then tried now. */
export function canContinue(job: JobInfo): boolean {
  return canResume(job.state) || job.waitsUntil != null || waitsForStorage(job)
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

export type JobSort = 'default' | 'newest' | 'oldest' | 'name' | 'size'

export const jobSorts: { value: JobSort; readonly label: string }[] = [
  { value: 'default', get label() { return t('transfers.sorts.default') } },
  { value: 'newest', get label() { return t('transfers.sorts.newest') } },
  { value: 'oldest', get label() { return t('transfers.sorts.oldest') } },
  { value: 'name', get label() { return t('transfers.sorts.name') } },
  { value: 'size', get label() { return t('transfers.sorts.size') } },
]

const collator = new Intl.Collator(undefined, { numeric: true, sensitivity: 'base' })

// When a job completed, or was added, as the server writes it: times written alike are in order as their text is
const when = (job: JobInfo) => job.completed ?? job.added ?? ''
const order = (a: string, b: string) => (a < b ? -1 : a > b ? 1 : 0)

/** The jobs whose name or link has the search in it. */
export function search(jobs: JobInfo[], text: string): JobInfo[] {
  const needle = text.trim().toLocaleLowerCase()
  return needle ? jobs.filter((job) => jobName(job).toLocaleLowerCase().includes(needle) || job.reference.toLocaleLowerCase().includes(needle)) : jobs
}

/**
 * The jobs of a group, given as they were added, in the order asked for. By default the next to start is the queue's first, and
 * the newest every other group's.
 */
export function arrange(jobs: readonly JobInfo[], group: Group, sort: JobSort): JobInfo[] {
  const found = [...jobs]
  if (sort === 'default' && group === 'queue') return found
  const size = (job: JobInfo) => job.progress.total ?? job.progress.transferred
  switch (sort) {
    case 'oldest':
      return found.sort((a, b) => order(when(a), when(b)))
    case 'name':
      return found.sort((a, b) => collator.compare(jobName(a), jobName(b)))
    case 'size':
      return found.sort((a, b) => size(b) - size(a))
    default:
      return found.reverse().sort((a, b) => order(when(b), when(a)))
  }
}
