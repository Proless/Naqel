import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { api, dataOf } from '../api/client'
import type { NaqelEvent } from '../api/events'
import type { NaqelSettings, WorkFolderInfo } from '../lib/server-settings'
import type { UiSettings } from '../api/client'

/**
 * Naqel's own settings, which the whole UI needs for where downloads go by default: listed each time the events
 * connect, then taken from the events, which carry them whole. Before that, as before signing in, `ui` has the ones
 * the UI shows itself in, which the server tells anyone.
 */
export const useSettings = defineStore('settings', () => {
  const current = ref<NaqelSettings | null>(null)
  const before = ref<UiSettings | null>(null)
  const workFolder = ref<WorkFolderInfo | null>(null)

  async function loadWorkFolder(): Promise<void> {
    workFolder.value = dataOf(await api.GET('/api/v1/settings/work-folder'))
  }

  async function load(): Promise<void> {
    current.value = dataOf(await api.GET('/api/v1/settings'))
  }

  return {
    current,
    /** The scheme and language the UI shows itself in: the settings', or before them the server's word */
    ui: computed<UiSettings | null>(() => current.value ?? before.value),
    /** Takes what the server says the UI shows itself in, before the settings are known */
    takeUi(ui: UiSettings): void {
      before.value = ui
    },
    load,
    take(event: NaqelEvent | null): void {
      if (event?.type === 'settings') {
        current.value = event.settings as NaqelSettings
      }
    },
    /** Replaces the settings; they show as they're kept when their event comes. */
    async save(settings: NaqelSettings): Promise<void> {
      await api.PUT('/api/v1/settings', { body: settings })
    },
    /** Whether the user hasn't been offered plugins yet; no while the server doesn't say. */
    async offersPlugins(): Promise<boolean> {
      if (!current.value) await load().catch(() => undefined)
      return current.value?.pluginsOffered === false
    },
    /** Has the user not offered plugins again. */
    async pluginsOffered(): Promise<void> {
      if (!current.value || current.value.pluginsOffered) return
      await api.PUT('/api/v1/settings', { body: { ...current.value, pluginsOffered: true } })
    },
    /** The folder transfers work in, and what's in it, as it was when it was last asked for */
    workFolder,
    loadWorkFolder,
    /** Tries whether transfers can work in a folder, which fails with why they can't. */
    async testWorkFolder(path: string): Promise<void> {
      await api.POST('/api/v1/settings/work-folder/test', { body: { path } })
    },
    /** Has transfers work in a folder whose share or disk isn't there, as it is now. */
    async useWorkFolderWithoutMount(path: string): Promise<void> {
      await api.POST('/api/v1/settings/work-folder/use-without-mount', { body: { path } })
      await loadWorkFolder()
    },
  }
})
