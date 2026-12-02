import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api, dataOf } from '../api/client'
import type { NaqelEvent } from '../api/events'
import type { LocationInfo, StorageKindInfo, WriteMode } from '../lib/locations'

export type { LocationInfo } from '../lib/locations'

/**
 * The server's storage locations, where downloads can go, and the kinds of storage they can be: listed when they're
 * first needed, then listed again when the events say they changed.
 */
export const useLocations = defineStore('locations', () => {
  const all = ref<LocationInfo[]>([])
  const kinds = ref<StorageKindInfo[]>([])
  /** Whether they've been listed once, so the page shows skeletons until then. */
  const loaded = ref(false)

  async function load(): Promise<void> {
    const [locations, storageKinds] = await Promise.all([api.GET('/api/v1/locations'), api.GET('/api/v1/storage-kinds')])
    all.value = dataOf(locations)
    kinds.value = dataOf(storageKinds)
    loaded.value = true
  }

  return {
    all,
    kinds,
    loaded,
    load,
    /** Lists them again once they've changed, or after the connection was lost, if they're listed at all. */
    take(event: NaqelEvent | null): void {
      if (loaded.value && (event === null || event.type === 'locations')) {
        void load().catch(() => undefined)
      }
    },
    async add(name: string, kind: string, mode: WriteMode, settings: Record<string, string>): Promise<void> {
      await api.POST('/api/v1/locations', { body: { name, kind, mode, settings } })
    },
    async remove(name: string): Promise<void> {
      await api.DELETE('/api/v1/locations/{name}', { params: { path: { name } } })
    },
  }
})
