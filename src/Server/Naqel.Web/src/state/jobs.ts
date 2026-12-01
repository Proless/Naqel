import { computed, reactive } from 'vue'
import type { JobInfo, JobState } from '../api/client'
import type { NaqelEvent } from '../api/events'

/** Which downloads a list shows, as the desktop app's side bar does. */
export type JobFilter = 'all' | 'active' | 'completed' | 'failed'

export const jobFilters: readonly JobFilter[] = ['all', 'active', 'completed', 'failed']

export function matches(filter: JobFilter, state: JobState): boolean {
  switch (filter) {
    case 'active':
      return state !== 'Completed' && state !== 'Seeding' && state !== 'Failed'
    case 'completed':
      return state === 'Completed' || state === 'Seeding'
    case 'failed':
      return state === 'Failed'
    default:
      return true
  }
}

/**
 * The server's jobs as the UI shows them, in the order they were added: listed whole, then kept up to date by the
 * events, a job's changes replacing it and progress updating it.
 */
export function createJobs() {
  const byId = reactive(new Map<string, JobInfo>())

  const all = computed(() => [...byId.values()])
  const counts = computed(() => {
    const result: Record<JobFilter, number> = { all: 0, active: 0, completed: 0, failed: 0 }
    for (const job of byId.values()) {
      for (const filter of jobFilters) {
        if (matches(filter, job.state)) {
          result[filter]++
        }
      }
    }
    return result
  })

  return {
    all,
    counts,
    get(id: string): JobInfo | undefined {
      return byId.get(id)
    },
    filtered(filter: JobFilter): JobInfo[] {
      return all.value.filter((job) => matches(filter, job.state))
    },
    reset(jobs: JobInfo[]): void {
      byId.clear()
      jobs.forEach((job) => byId.set(job.id, job))
    },
    apply(event: NaqelEvent): void {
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
    },
  }
}

export type Jobs = ReturnType<typeof createJobs>
