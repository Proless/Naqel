import { defineStore } from 'pinia'
import { computed, shallowReactive, shallowRef } from 'vue'
import type { JobInfo } from '../api/client'
import type { NaqelEvent } from '../api/events'
import { activity, apply, counts, matches, outcome, type JobFilter } from '../lib/jobs'

/**
 * The server's jobs, in the order they were added: listed whole, then kept up to date by the events. Each job is
 * replaced by id, so a row re-renders only when its own job changes.
 */
export const useDownloads = defineStore('downloads', () => {
  const byId = shallowReactive(new Map<string, JobInfo>())
  /** Whether the jobs have been listed once, so the list shows skeleton rows until then. */
  const loaded = shallowRef(false)

  const all = computed(() => [...byId.values()])
  const filterCounts = computed(() => counts(byId.values()))
  const now = computed(() => activity(byId.values()))

  function filtered(filter: JobFilter): JobInfo[] {
    return all.value.filter((job) => matches(filter, job.state))
  }

  function reset(jobs: JobInfo[]): void {
    byId.clear()
    jobs.forEach((job) => byId.set(job.id, job))
    loaded.value = true
  }

  /** Takes an event in, and says whether it ended a job, for a toast. */
  function take(event: NaqelEvent): ReturnType<typeof outcome> {
    apply(byId, event)
    return outcome(event)
  }

  return { all, counts: filterCounts, activity: now, loaded, filtered, reset, take, get: (id: string) => byId.get(id) }
})
