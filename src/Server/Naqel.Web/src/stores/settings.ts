import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { api, dataOf } from '../api/client'
import type { NaqelEvent } from '../api/events'
import type { NaqelSettings } from '../lib/server-settings'
import type { UiSettings } from '../api/client'

/**
 * Naqel's own settings, which the whole UI needs for where downloads go by default: listed each time the events
 * connect, then taken from the events, which carry them whole. Before that, as before signing in, `ui` has the ones
 * the UI shows itself in, which the server tells anyone.
 */
export const useSettings = defineStore('settings', () => {
  const current = ref<NaqelSettings | null>(null)
  const before = ref<UiSettings | null>(null)

  async function load(): Promise<void> {
    current.value = dataOf(await api.GET('/api/v1/settings'))
  }

  return {
    current,
    /** The design, scheme and language the UI shows itself in: the settings', or before them the server's word */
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
  }
})
