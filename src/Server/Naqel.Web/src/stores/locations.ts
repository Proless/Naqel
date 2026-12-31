import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api, dataOf } from '../api/client'
import type { NaqelEvent } from '../api/events'
import { placeOf } from '../lib/destinations'
import { setLocationTitles } from '../lib/locations'
import type { LocationInfo, LocationItem, LocationDetails, LocationTest, StorageKindInfo, TrashedItem } from '../lib/locations'
import { translatePlugin } from '../i18n/plugins'

export type { LocationInfo } from '../lib/locations'

/** How long a location's details are taken as they were: the server asks a storage no more often either. */
export const DETAILS_FOR = 5 * 60_000

/**
 * The server's storage locations, where transfers read from and save to, what's in them, and the kinds of storage they can be: listed when they're
 * first needed, then listed again when the events say they changed; and how much room each has, asked as they're listed and once a transfer saved
 * something there, every five minutes at most.
 */
export const useLocations = defineStore('locations', () => {
  const all = ref<LocationInfo[]>([])
  const kinds = ref<StorageKindInfo[]>([])
  /** Whether they've been listed once, so the page shows skeletons until then. */
  const loaded = ref(false)
  /** Where each location really is and how much room it has, as its storage said it last; nothing for one that couldn't be asked. */
  const details = ref<Record<string, LocationDetails>>({})
  /** Counts the transfers that ended in each location, so a list of its files is read again; a move takes them from where they were, too. */
  const changes = ref<Record<string, number>>({})
  // When each was asked, with its settings then, as others are another storage, and the one to be asked again later
  const asked = new Map<string, { at: number; settings: string }>()
  const later = new Map<string, ReturnType<typeof setTimeout>>()

  async function load(): Promise<void> {
    const [locations, storageKinds] = await Promise.all([api.GET('/api/v1/locations'), api.GET('/api/v1/storage-kinds')])
    all.value = dataOf(locations)
    setLocationTitles(all.value)
    kinds.value = dataOf(storageKinds)
    loaded.value = true
    all.value.forEach((location) => askDetails(location.name))
  }

  /** Asks for a location's details, unless that's known from the last five minutes, or once they're over. */
  function askDetails(name: string, whenOver = false): void {
    const location = all.value.find((each) => each.name === name)
    if (!location?.available) return
    const settings = JSON.stringify(location.settings)
    const last = asked.get(name)
    // One whose share is missing may be back any time
    const left = last?.settings === settings && !details.value[name]?.missing ? last.at + DETAILS_FOR - Date.now() : 0
    if (left > 0) {
      if (whenOver && !later.has(name)) later.set(name, setTimeout(() => askDetails(name), left))
      return
    }
    clearTimeout(later.get(name))
    later.delete(name)
    asked.set(name, { at: Date.now(), settings })
    void api
      .GET('/api/v1/locations/{name}/details', { params: { path: { name } } })
      .then((answer) => (details.value = { ...details.value, [name]: dataOf(answer) }))
      // What it said before may be wrong by now, so it goes; asked again as they're listed the next time
      .catch(() => {
        asked.delete(name)
        const { [name]: _, ...others } = details.value
        details.value = others
      })
  }

  /** Asks for them at once, as they changed, or may have. */
  function askDetailsAnew(name: string): void {
    asked.delete(name)
    askDetails(name)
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
    details,
    changes,
    load,
    /** Lists them again once they've changed, or after the connection was lost, if they're listed at all. */
    take(event: NaqelEvent | null): void {
      if (!loaded.value) return
      if (event === null || event.type === 'locations') {
        // Whatever changed, such as a share that went missing, may be what they say
        asked.clear()
        void load().catch(() => undefined)
      } else if (event.type === 'transfer' && (event.kind === 'Completed' || event.transfer.state === 'Failed')) {
        const { transfer } = event
        const names = new Set([transfer.destination, transfer.move ? transfer.source : null].flatMap((link) => placeOf(link)?.name ?? []))
        for (const name of names) {
          changes.value = { ...changes.value, [name]: (changes.value[name] ?? 0) + 1 }
          askDetails(name, true)
        }
      }
    },
    /** Adds a location, called this, with a short name for its links or null for one made from its name, and lists them again, so a choice of locations has it at once. */
    async add(title: string, name: string | null, kind: string, settings: Record<string, string>, maxActiveTransfers: number | null): Promise<LocationInfo> {
      const added = dataOf(await api.POST('/api/v1/locations', { body: { name, title, kind, settings, maxActiveTransfers } }))
      await load().catch(() => undefined)
      return added
    },
    /** Changes what a location is called and its settings; a secret not sent is kept. */
    async update(name: string, title: string, settings: Record<string, string>, maxActiveTransfers: number | null): Promise<LocationInfo> {
      return dataOf(await api.PUT('/api/v1/locations/{name}', { params: { path: { name } }, body: { title, settings, maxActiveTransfers } }))
    },
    /** Tries a kept location: lists its folder, and writes a file there and deletes it, where its storage can delete. */
    async test(name: string): Promise<LocationTest> {
      const result = dataOf(await api.POST('/api/v1/locations/{name}/test', { params: { path: { name } } }))
      askDetailsAnew(name)
      return result
    },
    /** Tries settings before they're kept; with the name of the location being changed, a secret not sent is its. */
    async testSettings(kind: string, settings: Record<string, string>, name: string | null): Promise<LocationTest> {
      return dataOf(await api.POST('/api/v1/locations/test', { body: { kind, settings, name } }))
    },
    /** Goes on with its folder as it is, without the share or disk it was on. */
    async useWithoutMount(name: string): Promise<void> {
      const answer = dataOf(await api.POST('/api/v1/locations/{name}/use-without-mount', { params: { path: { name } } }))
      details.value = { ...details.value, [name]: answer }
    },
    async remove(name: string): Promise<void> {
      await api.DELETE('/api/v1/locations/{name}', { params: { path: { name } } })
    },
    /** What's in a folder of a location, folders first; its root for an empty path. */
    async browse(name: string, path: string): Promise<LocationItem[]> {
      return dataOf(await api.GET('/api/v1/locations/{name}/items', { params: { path: { name }, query: { path } } }))
    },
    /**
     * Has the browser save a file on the user's device, or a folder or several of either as a ZIP file, in its own downloads, where it can be
     * paused and resumed. It's asked for once before that, and stopped as it begins, as the browser wouldn't say why one can't be read.
     */
    async saveToDevice(name: string, paths: string[]): Promise<void> {
      const location = `/api/v1/locations/${encodeURIComponent(name)}`
      let content: string
      let begun: { response: Response }
      if (paths.length === 1) {
        content = `${location}/content?path=${encodeURIComponent(paths[0]!)}`
        begun = await api.GET('/api/v1/locations/{name}/content', { params: { path: { name }, query: { path: paths[0]! } }, parseAs: 'stream' })
      } else {
        // The server keeps which they are, as an address would be too long for many
        const { id } = dataOf(await api.POST('/api/v1/locations/{name}/archives', { params: { path: { name } }, body: { paths } }))
        content = `${location}/archives/${id}/content`
        begun = await api.GET('/api/v1/locations/{name}/archives/{archiveId}/content', { params: { path: { name, archiveId: id } }, parseAs: 'stream' })
      }
      await begun.response.body?.cancel()
      const link = document.createElement('a')
      link.href = content
      link.download = ''
      link.click()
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
      askDetailsAnew(name)
    },
    async emptyTrash(name: string): Promise<void> {
      await api.DELETE('/api/v1/locations/{name}/trash', { params: { path: { name } } })
      askDetailsAnew(name)
    },
  }
})
