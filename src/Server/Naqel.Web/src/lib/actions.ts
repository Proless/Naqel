import type { JobInfo, JobState } from '../api/client'
import { t } from '../i18n'
import { jobName } from './format'

/** Whether a job can be paused now, as on the desktop. */
export function canPause(state: JobState): boolean {
  return !(state === 'Paused' || state === 'Completed' || state === 'Seeding' || state === 'Failed' || state === 'Finishing')
}

/** Whether a job can be resumed, or tried again when it failed. */
export function canResume(state: JobState): boolean {
  return state === 'Paused' || state === 'Failed'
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

export type JobSort = 'newest' | 'oldest' | 'name' | 'size' | 'progress'

export const jobSorts: { value: JobSort; readonly label: string }[] = [
  { value: 'newest', get label() { return t('transfers.sorts.newest') } },
  { value: 'oldest', get label() { return t('transfers.sorts.oldest') } },
  { value: 'name', get label() { return t('transfers.sorts.name') } },
  { value: 'size', get label() { return t('transfers.sorts.size') } },
  { value: 'progress', get label() { return t('transfers.sorts.progress') } },
]

const collator = new Intl.Collator(undefined, { numeric: true, sensitivity: 'base' })

/** The jobs whose name or link has the search in it, in the order asked for. */
export function arrange(jobs: JobInfo[], search: string, sort: JobSort): JobInfo[] {
  const needle = search.trim().toLocaleLowerCase()
  const found = needle
    ? jobs.filter((job) => jobName(job).toLocaleLowerCase().includes(needle) || job.reference.toLocaleLowerCase().includes(needle))
    : [...jobs]
  const size = (job: JobInfo) => job.progress.total ?? job.progress.transferred
  const share = (job: JobInfo) => (job.progress.total ? job.progress.transferred / job.progress.total : 0)
  switch (sort) {
    case 'oldest':
      return found
    case 'name':
      return found.sort((a, b) => collator.compare(jobName(a), jobName(b)))
    case 'size':
      return found.sort((a, b) => size(b) - size(a))
    case 'progress':
      return found.sort((a, b) => share(b) - share(a))
    default:
      return found.reverse()
  }
}
