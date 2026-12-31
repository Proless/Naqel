import { defineStore } from 'pinia'
import { computed, shallowReactive, shallowRef } from 'vue'
import { api, dataOf, serverMessage, type TransferInfo } from '../api/client'
import type { components } from '../api/schema'
import type { NaqelEvent } from '../api/events'
import { activity, apply, type Added, type NewTransfer, type WriteMode } from '../lib/transfers'

/**
 * How transfers are added: what they do with a file that's there (the setting's unless given), the resolver chosen for
 * them (the first that takes each link unless given), and their labels.
 */
export type AddOptions = { writeMode?: WriteMode; labels?: string[] }

/**
 * The server's transfers, of every type, in the order they were added: listed whole, then kept up to date by the events. Each transfer is
 * replaced by id, so a row re-renders only when its own transfer changes.
 */
export const useTransfers = defineStore('transfers', () => {
  const byId = shallowReactive(new Map<string, TransferInfo>())
  /** Whether the transfers have been listed once, so the list shows skeleton rows until then. */
  const loaded = shallowRef(false)

  const all = computed(() => [...byId.values()])
  const now = computed(() => activity(byId.values()))

  function reset(transfers: TransferInfo[]): void {
    byId.clear()
    transfers.forEach((transfer) => byId.set(transfer.id, transfer))
    loaded.value = true
  }

  function take(event: NaqelEvent): void {
    apply(byId, event)
  }

  /**
   * Adds transfers in one step, each from what it reads to where it goes, or where the rules say without that, as the options say, with its own
   * settings where it has any; says for each, in their order, whether it was added, or why not. Stopped by the signal before that step, it adds none.
   */
  async function addAll(transfers: NewTransfer[], { writeMode, labels }: AddOptions = {}, signal?: AbortSignal): Promise<Added[]> {
    const body = transfers.map(({ reference, destination, folder, title, settings, resolver, move }) => ({
      reference,
      destination,
      folder,
      title,
      writeMode,
      resolver,
      labels: labels?.length ? labels : undefined,
      settings,
      move,
    }))
    return dataOf(await api.POST('/api/v1/transfers/batch', { body, signal })).map(({ error }) =>
      error ? { error: serverMessage(error.key, error.arguments, error.message), code: error.code } : {},
    )
  }

  const reasons = (failures: components['schemas']['TransferFailure'][]) => failures.map(({ error }) => serverMessage(error.key, error.arguments, error.message))
  const path = (id: string) => ({ params: { path: { transferId: id } } })

  return {
    all,
    activity: now,
    loaded,
    reset,
    take,
    get: (id: string) => byId.get(id),
    addAll,
    /** Keeps a file from this device with the server, such as a torrent file, and gives the link to add it by */
    storeFile: async (file: File): Promise<string> =>
      dataOf(
        await api.POST('/api/v1/transfers/files', {
          params: { query: { name: file.name } },
          // The file as it is, which the description can only call a stream
          body: file as never,
          bodySerializer: (body) => body as unknown as Blob,
          headers: { 'Content-Type': 'application/octet-stream' },
        }),
      ).link,
    setResolver: (id: string, resolver: string) => api.PUT('/api/v1/transfers/{transferId}/resolver', { ...path(id), body: { resolver } }),
    /** Pauses transfers, each by itself, in one request; says of each that couldn't be why. So do resuming and removing. */
    pause: async (ids: string[]) => reasons(dataOf(await api.POST('/api/v1/transfers/pause', { body: ids }))),
    resume: async (ids: string[]) => reasons(dataOf(await api.POST('/api/v1/transfers/resume', { body: ids }))),
    remove: async (ids: string[], deleteData: boolean) => reasons(dataOf(await api.POST('/api/v1/transfers/remove', { params: { query: { deleteData } }, body: ids }))),
    /** The links its files come from, besides its own, as far as they're known now. */
    linksOf: async (id: string) => dataOf(await api.GET('/api/v1/transfers/{transferId}/links', path(id))),
    setLimits: (id: string, limits: components['schemas']['TransferLimits']) =>
      api.PUT('/api/v1/transfers/{transferId}/limits', { ...path(id), body: limits }),
    setLabels: (id: string, labels: string[]) => api.PUT('/api/v1/transfers/{transferId}/labels', { ...path(id), body: labels }),
  }
})
