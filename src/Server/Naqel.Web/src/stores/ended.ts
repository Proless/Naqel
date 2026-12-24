import { defineStore } from 'pinia'
import { shallowRef } from 'vue'
import type { JobInfo } from '../api/client'
import type { NaqelEvent } from '../api/events'

/** How a transfer the user hears about ended. */
export type Ending = 'failed' | 'completed'

/**
 * The transfers that ended, and the user hasn't heard about yet or hasn't dismissed: what the notices say
 * (composables/useEndedNotices.ts), one for those that failed and one for those that completed, however many there are.
 */
export const useEnded = defineStore('ended', () => {
  const failed = shallowRef<JobInfo[]>([])
  const completed = shallowRef<JobInfo[]>([])
  const of = { failed, completed }

  const without = (jobs: JobInfo[], id: string) => (jobs.some((job) => job.id === id) ? jobs.filter((job) => job.id !== id) : jobs)

  return {
    failed,
    completed,
    /** Takes an event in: a transfer that ended is news, and one that failed no longer is once it's tried again or removed. */
    take(event: NaqelEvent): void {
      if (event.type !== 'job') return
      const { kind, job } = event
      if (kind === 'Failed') {
        failed.value = [...without(failed.value, job.id), job]
      } else if (kind === 'Removed' || job.state !== 'Failed') {
        failed.value = without(failed.value, job.id)
      }
      if (kind === 'Completed') completed.value = [...without(completed.value, job.id), job]
    },
    /** Keeps only those that still are failed, where the transfers were listed anew. */
    reset(jobs: JobInfo[]): void {
      const still = new Set(jobs.filter((job) => job.state === 'Failed').map((job) => job.id))
      if (failed.value.some((job) => !still.has(job.id))) failed.value = failed.value.filter((job) => still.has(job.id))
    },
    /** The user has heard about those that ended so, or without saying which, needn't hear about any. */
    heard(ending?: Ending): void {
      for (const jobs of ending ? [of[ending]] : [failed, completed]) {
        if (jobs.value.length > 0) jobs.value = []
      }
    },
  }
})
