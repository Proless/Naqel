import { computed, watchEffect } from 'vue'
import { i18n, languages, supportedLanguages, type Language } from '../i18n'
import { languageStorageKey, parseStoredLanguage, resolveLanguage } from '../lib/language'
import { useSettings } from '../stores/settings'

const browserLanguages = () => (typeof navigator === 'undefined' ? [] : [...navigator.languages])

/**
 * The UI's language: Naqel's `language` setting, the same in every browser and the desktop app's window, or
 * the browser's when none is selected, which the server tells the sign-in page too; until it does, the language stored
 * in this browser. Setting it saves the settings, and the UI switches when their event arrives.
 */
export function useLanguage() {
  const settings = useSettings()
  const selected = computed(() => settings.ui?.language ?? null)
  const language = computed<Language>(() => {
    if (!settings.ui) {
      const stored = parseStoredLanguage(readStoredLanguage())
      if (stored && supportedLanguages.includes(stored.language as Language)) return stored.language as Language
    }
    return resolveLanguage(selected.value, browserLanguages(), supportedLanguages) as Language
  })
  return {
    /** The language selected in the settings, or null for the browser's */
    selected,
    /** The language the UI uses now */
    language,
    /** Its text direction: a side panel opens at the end of a line, which is the left in right to left */
    dir: computed(() => languages[language.value].dir),
    /** The language the browser's preferences resolve to */
    browserLanguage: computed(() => resolveLanguage(null, browserLanguages(), supportedLanguages) as Language),
    ready: computed(() => settings.current !== null),
    /** Saves the language setting: a tag, or null for the browser's */
    async setLanguage(language: string | null): Promise<void> {
      if (settings.current) await settings.save({ ...settings.current, language })
    },
  }
}

function readStoredLanguage(): string | null {
  try {
    return localStorage.getItem(languageStorageKey)
  } catch {
    return null
  }
}

/** Applies the UI's language, and again as it changes: the catalog, <html lang> and dir; App.vue calls it once. */
export function applyLanguage() {
  const { language, dir } = useLanguage()
  watchEffect(() => {
    i18n.global.locale.value = language.value
    document.documentElement.lang = language.value
    document.documentElement.dir = dir.value
    try {
      localStorage.setItem(languageStorageKey, JSON.stringify({ language: language.value, dir: dir.value }))
    } catch {
      // Private windows may keep nothing; the settings still say
    }
  })
  return { ui: computed(() => languages[language.value].ui), dir }
}
