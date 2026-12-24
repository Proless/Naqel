import { defineStore } from 'pinia'
import { computed, shallowReactive, shallowRef } from 'vue'
import { api, dataOf, NaqelError, type JobInfo, type NaqelErrorCode } from '../api/client'
import type { components } from '../api/schema'
import type { NaqelEvent } from '../api/events'
import { activity, apply, counts, matches, outcome, type JobFilter, type WriteMode } from '../lib/jobs'

/**
 * The server's jobs, its transfers in every direction, in the order they were added: listed whole, then kept up to date by the events. Each job is
 * replaced by id, so a row re-renders only when its own job changes.
 */
/**
 * How transfers are added: what they do with a file that's there (the setting's unless given), the engine chosen for
 * them (the first that takes each link unless given), and their labels.
 */
export type AddOptions = { writeMode?: WriteMode; engine?: string; labels?: string[] }

/** A transfer's own settings for each engine that may run it, by the engine's name. */
export type EngineSettings = Record<string, Record<string, string>>

export const useTransfers = defineStore('transfers', () => {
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

  /**
   * Adds each transfer, from what it reads to where it goes, or where the rules say without that, as the options say, with its own settings where it has any;
   * says for each whether it was added, or why not.
   */
  async function addEach(transfers: { reference: string; destination?: string; settings?: EngineSettings; engine?: string }[], options: AddOptions = {}): Promise<({ reference: string } & Added)[]> {
    const results: ({ reference: string } & Added)[] = []
    for (const { reference, destination, settings, engine } of transfers) {
      results.push({ reference, ...(await addOne(reference, destination, settings, engine ? { ...options, engine } : options)) })
    }
    return results
  }

  /** Nothing when it was added; otherwise why not, and the error's code, such as UnsupportedLink when no plugin handles it. */
  type Added = { error?: string; code?: NaqelErrorCode }
  async function addOne(reference: string, destination: string | undefined, settings: EngineSettings | undefined, { writeMode, engine, labels }: AddOptions): Promise<Added> {
    try {
      await api.POST('/api/v1/jobs', { body: { reference, destination, writeMode, engine, labels: labels?.length ? labels : undefined, settings } })
      return {}
    } catch (error) {
      return error instanceof NaqelError ? { error: error.message, code: error.code } : { error: String(error) }
    }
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
    addEach,
    pause: (id: string) => api.POST('/api/v1/jobs/{jobId}/pause', path(id)),
    resume: (id: string) => api.POST('/api/v1/jobs/{jobId}/resume', path(id)),
    remove: (id: string, deleteData: boolean) =>
      api.DELETE('/api/v1/jobs/{jobId}', { params: { path: { jobId: id }, query: { deleteData } } }),
    setLimits: (id: string, limits: components['schemas']['JobLimits']) =>
      api.PUT('/api/v1/jobs/{jobId}/limits', { ...path(id), body: limits }),
    setLabels: (id: string, labels: string[]) => api.PUT('/api/v1/jobs/{jobId}/labels', { ...path(id), body: labels }),
  }
})
