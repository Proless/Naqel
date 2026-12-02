import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api, dataOf } from '../api/client'
import type { NaqelEvent } from '../api/events'
import type { NaqelSettings } from '../lib/server-settings'

/**
 * Naqel's own settings, which the whole UI needs for where downloads go by default: listed each time the events
 * connect, then taken from the events, which carry them whole.
 */
export const useSettings = defineStore('settings', () => {
  const current = ref<NaqelSettings | null>(null)

  async function load(): Promise<void> {
    current.value = dataOf(await api.GET('/api/v1/settings'))
  }

  return {
    current,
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
