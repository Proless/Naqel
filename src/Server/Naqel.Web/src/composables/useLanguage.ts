import { computed, watchEffect } from 'vue'
import { i18n, languages, spoken, type Language } from '../i18n'
import { languageKey, rememberedLanguage, resolveLanguage } from '../lib/language'
import { useSettings } from '../stores/settings'

const browser = () => (typeof navigator === 'undefined' ? [] : [...navigator.languages])

/**
 * The language the UI speaks (ADR-0027): Naqel's setting, the same in every browser and the desktop app's window, or
 * the browser's when none is chosen; what this browser spoke last until the settings arrive. Choosing one saves the
 * settings, and it's spoken when their event comes.
 */
export function useLanguage() {
  const settings = useSettings()
  const chosen = computed(() => settings.current?.language ?? null)
  const language = computed<Language>(() => {
    if (!settings.current) {
      const last = rememberedLanguage(remembered())
      if (last && spoken.includes(last.language as Language)) return last.language as Language
    }
    return resolveLanguage(chosen.value, browser(), spoken) as Language
  })
  return {
    /** The language chosen, or null for the browser's */
    chosen,
    /** The language spoken now */
    language,
    /** Which way it writes: a side panel opens at the end of its lines, the left in right to left */
    dir: computed(() => languages[language.value].dir),
    /** The language the browser's would be */
    browsers: computed(() => resolveLanguage(null, browser(), spoken) as Language),
    ready: computed(() => settings.current !== null),
    async choose(language: string | null): Promise<void> {
      if (settings.current) await settings.save({ ...settings.current, language })
    },
  }
}

function remembered(): string | null {
  try {
    return localStorage.getItem(languageKey)
  } catch {
    return null
  }
}

/** Speaks the UI's language, and again as it changes: the catalog, <html lang> and its direction; App.vue does it once. */
export function applyLanguage() {
  const { language, dir } = useLanguage()
  watchEffect(() => {
    i18n.global.locale.value = language.value
    document.documentElement.lang = language.value
    document.documentElement.dir = dir.value
    try {
      localStorage.setItem(languageKey, JSON.stringify({ language: language.value, dir: dir.value }))
    } catch {
      // Private windows may keep nothing; the settings still say
    }
  })
  return { ui: computed(() => languages[language.value].ui), dir }
}
