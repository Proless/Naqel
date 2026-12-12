import { defineStore } from 'pinia'
import { watch } from 'vue'
import { api, dataOf } from '../api/client'
import type { NaqelEvent } from '../api/events'
import { i18n } from '../i18n'
import { pluginWords } from '../i18n/words'

/**
 * The plugins' words in the UI's language (ADR-0028), which `word` reads: listed once connected, again when the plugins
 * change, and whenever the language does. English needs none, as the plugins send it.
 */
export const useWords = defineStore('words', () => {
  let connected = false

  async function load(): Promise<void> {
    const language = i18n.global.locale.value
    const words = language === 'en' ? {} : dataOf(await api.GET('/api/v1/plugins/words/{language}', { params: { path: { language } } }))
    // The language may have changed meanwhile; the newer call sets them
    if (language === i18n.global.locale.value) pluginWords.value = words as Record<string, Record<string, string>>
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
