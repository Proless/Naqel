import { defineStore } from 'pinia'
import { watch } from 'vue'
import { api, dataOf } from '../api/client'
import type { NaqelEvent } from '../api/events'
import { i18n } from '../i18n'
import { pluginMessages } from '../i18n/plugins'

/**
 * The plugins' translations into the UI's language (ADR-0028), which `translatePlugin` reads: loaded once connected,
 * again when the plugins change, and whenever the language does. English needs none, as the plugins send it.
 */
export const usePluginMessages = defineStore('pluginMessages', () => {
  let connected = false

  async function load(): Promise<void> {
    const language = i18n.global.locale.value
    const messages = language === 'en' ? {} : dataOf(await api.GET('/api/v1/plugins/translations/{language}', { params: { path: { language } } }))
    // The language may have changed meanwhile; the newer call sets them
    if (language === i18n.global.locale.value) pluginMessages.value = messages as Record<string, Record<string, string>>
  }

  watch(i18n.global.locale, () => {
    if (connected) void load().catch(() => undefined)
  })

  return {
    load,
    take(event: NaqelEvent | null): void {
      if (event === null || event.type === 'plugins') {
        connected = true
        void load().catch(() => undefined)
      }
    },
  }
})
