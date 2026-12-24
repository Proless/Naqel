import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api, dataOf } from '../api/client'
import type { NaqelEvent } from '../api/events'
import type { LocationInfo, LocationItem, LocationSpace, LocationTest, StorageKindInfo, TrashedItem } from '../lib/locations'
import { translatePlugin } from '../i18n/plugins'

export type { LocationInfo } from '../lib/locations'

/**
 * The server's storage locations, where transfers read from and save to, what's in them, and the kinds of storage they can be: listed when they're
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
    /** A kind of storage's title, in the UI's language from its plugin's words */
    titleOf: (kind: string) => {
      const found = kinds.value.find((each) => each.kind === kind)
      return found ? translatePlugin(found.pluginId, `storageKinds.${found.kind}.title`, found.title) : kind
    },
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
    /** Adds a location, and lists them again, so a choice of locations has it at once. */
    async add(name: string, kind: string, settings: Record<string, string>): Promise<LocationInfo> {
      const added = dataOf(await api.POST('/api/v1/locations', { body: { name, kind, settings } }))
      await load().catch(() => undefined)
      return added
    },
    /** Changes a location's settings; a secret not sent is kept. */
    async update(name: string, settings: Record<string, string>): Promise<LocationInfo> {
      return dataOf(await api.PUT('/api/v1/locations/{name}', { params: { path: { name } }, body: { settings } }))
    },
    /** Tries a kept location: lists its folder, and writes a file there and deletes it, where its storage can delete. */
    async test(name: string): Promise<LocationTest> {
      return dataOf(await api.POST('/api/v1/locations/{name}/test', { params: { path: { name } } }))
    },
    /** Tries settings before they're kept; with the name of the location being changed, a secret not sent is its. */
    async testSettings(kind: string, settings: Record<string, string>, name: string | null): Promise<LocationTest> {
      return dataOf(await api.POST('/api/v1/locations/test', { body: { kind, settings, name } }))
    },
    /** How much room a location has, as its storage says it. */
    async space(name: string): Promise<LocationSpace> {
      return dataOf(await api.GET('/api/v1/locations/{name}/space', { params: { path: { name } } }))
    },
    async remove(name: string): Promise<void> {
      await api.DELETE('/api/v1/locations/{name}', { params: { path: { name } } })
    },
    /** What's in a folder of a location, folders first; its root for an empty path. */
    async browse(name: string, path: string): Promise<LocationItem[]> {
      return dataOf(await api.GET('/api/v1/locations/{name}/items', { params: { path: { name }, query: { path } } }))
    },
    async createFolder(name: string, path: string): Promise<LocationItem> {
      return dataOf(await api.POST('/api/v1/locations/{name}/folders', { params: { path: { name } }, body: { path } }))
    },
    /** Moves or renames a file or folder within a location; the transfers that saved it keep up. */
    async move(name: string, path: string, to: string): Promise<LocationItem> {
      return dataOf(await api.POST('/api/v1/locations/{name}/items/move', { params: { path: { name } }, body: { path, to } }))
    },
    /** Deletes a file or folder, into the location's trash. */
    async trash(name: string, path: string): Promise<TrashedItem> {
      return dataOf(await api.POST('/api/v1/locations/{name}/items/trash', { params: { path: { name } }, body: { path } }))
    },
    async listTrash(name: string): Promise<TrashedItem[]> {
      return dataOf(await api.GET('/api/v1/locations/{name}/trash', { params: { path: { name } } }))
    },
    /** Moves something in the trash back to where it was. */
    async restore(name: string, trashedId: string): Promise<LocationItem> {
      return dataOf(await api.POST('/api/v1/locations/{name}/trash/{trashedId}/restore', { params: { path: { name, trashedId } } }))
    },
    /** Deletes something in the trash for good. */
    async deleteTrashed(name: string, trashedId: string): Promise<void> {
      await api.DELETE('/api/v1/locations/{name}/trash/{trashedId}', { params: { path: { name, trashedId } } })
    },
    async emptyTrash(name: string): Promise<void> {
      await api.DELETE('/api/v1/locations/{name}/trash', { params: { path: { name } } })
    },
  }
})
