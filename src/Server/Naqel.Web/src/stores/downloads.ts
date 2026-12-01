import { defineStore } from 'pinia'
import { computed, shallowReactive, shallowRef } from 'vue'
import { api, dataOf, NaqelError, type JobInfo } from '../api/client'
import type { components } from '../api/schema'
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

  /** Adds each link as a job, to the destination or the default one; says for each whether it was added, or why not. */
  async function add(links: string[], destination: string | null): Promise<{ link: string; error?: string }[]> {
    const results: { link: string; error?: string }[] = []
    for (const link of links) {
      try {
        await api.POST('/api/v1/jobs', { body: { reference: link, destination } })
        results.push({ link })
      } catch (error) {
        results.push({ link, error: error instanceof NaqelError ? error.message : String(error) })
      }
    }
    return results
  }

  const path = (id: string) => ({ params: { path: { jobId: id } } })

  return {
    all,
    counts: filterCounts,
    activity: now,
    loaded,
    filtered,
    reset,
    take,
    get: (id: string) => byId.get(id),
    add,
    pause: (id: string) => api.POST('/api/v1/jobs/{jobId}/pause', path(id)),
    resume: (id: string) => api.POST('/api/v1/jobs/{jobId}/resume', path(id)),
    remove: (id: string, deleteData: boolean) =>
      api.DELETE('/api/v1/jobs/{jobId}', { params: { path: { jobId: id }, query: { deleteData } } }),
    setLimits: (id: string, limits: components['schemas']['JobLimits']) =>
      api.PUT('/api/v1/jobs/{jobId}/limits', { ...path(id), body: limits }),
    setLabels: (id: string, labels: string[]) => api.PUT('/api/v1/jobs/{jobId}/labels', { ...path(id), body: labels }),
  }
})
