import { defineStore } from 'pinia'
import { computed, shallowReactive, shallowRef } from 'vue'
import { api, dataOf, serverMessage, type JobInfo, type NaqelErrorCode } from '../api/client'
import type { components } from '../api/schema'
import type { NaqelEvent } from '../api/events'
import { activity, apply, counts, matches, outcome, type JobFilter, type WriteMode } from '../lib/jobs'

/**
 * How transfers are added: what they do with a file that's there (the setting's unless given), the resolver chosen for
 * them (the first that takes each link unless given), and their labels.
 */
export type AddOptions = { writeMode?: WriteMode; resolver?: string; labels?: string[] }

/** A transfer's own settings for each resolver it may go to, by the resolver's name. */
export type ResolverSettings = Record<string, Record<string, string>>

/** A transfer to add: what it reads, where it goes, its own settings, and its resolver where it's another than the others'. */
export type NewTransfer = { reference: string; destination?: string; settings?: ResolverSettings; resolver?: string }

/** Nothing for a transfer that was added; otherwise why it wasn't, and the error's code, such as UnsupportedLink when no plugin handles it. */
export type Added = { error?: string; code?: NaqelErrorCode }

/**
 * The server's jobs, its transfers in every direction, in the order they were added: listed whole, then kept up to date by the events. Each job is
 * replaced by id, so a row re-renders only when its own job changes.
 */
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
   * Adds transfers in one step, each from what it reads to where it goes, or where the rules say without that, as the options say, with its own
   * settings where it has any; says for each, in their order, whether it was added, or why not. Stopped by the signal before that step, it adds none.
   */
  async function addAll(transfers: NewTransfer[], { writeMode, resolver, labels }: AddOptions = {}, signal?: AbortSignal): Promise<Added[]> {
    const body = transfers.map(({ reference, destination, settings, resolver: own }) => ({
      reference,
      destination,
      writeMode,
      resolver: own ?? resolver,
      labels: labels?.length ? labels : undefined,
      settings,
    }))
    return dataOf(await api.POST('/api/v1/jobs/batch', { body, signal })).map(({ error }) =>
      error ? { error: serverMessage(error.key, error.arguments, error.message), code: error.code } : {},
    )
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
    addAll,
    /** Keeps a file from this device with the server, such as a torrent file, and gives the link to add it by */
    keepFile: async (file: File): Promise<string> =>
      dataOf(
        await api.POST('/api/v1/jobs/files', {
          params: { query: { name: file.name } },
          // The file as it is, which the description can only call a stream
          body: file as never,
          bodySerializer: (body) => body as unknown as Blob,
          headers: { 'Content-Type': 'application/octet-stream' },
        }),
      ).link,
    setResolver: (id: string, resolver: string) => api.PUT('/api/v1/jobs/{jobId}/resolver', { ...path(id), body: { resolver } }),
    pause: (id: string) => api.POST('/api/v1/jobs/{jobId}/pause', path(id)),
    resume: (id: string) => api.POST('/api/v1/jobs/{jobId}/resume', path(id)),
    remove: (id: string, deleteData: boolean) =>
      api.DELETE('/api/v1/jobs/{jobId}', { params: { path: { jobId: id }, query: { deleteData } } }),
    setLimits: (id: string, limits: components['schemas']['JobLimits']) =>
      api.PUT('/api/v1/jobs/{jobId}/limits', { ...path(id), body: limits }),
    setLabels: (id: string, labels: string[]) => api.PUT('/api/v1/jobs/{jobId}/labels', { ...path(id), body: labels }),
  }
})
