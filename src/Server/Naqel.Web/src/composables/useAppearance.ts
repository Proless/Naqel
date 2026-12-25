import { usePreferredDark } from '@vueuse/core'
import { computed, watchEffect } from 'vue'
import { remembered, schemeKey, showsDark, type Scheme } from '../lib/appearance'
import { useSettings } from '../stores/settings'

// What this browser showed last, until the settings arrive
function rememberedHere(): Scheme | null {
  try {
    return remembered(localStorage.getItem(schemeKey))
  } catch {
    return null
  }
}
const atStart = rememberedHere()

/**
 * Whether the UI is light or dark: Naqel's setting, the same in every browser and the desktop app's window, and what
 * this browser showed last until it arrives. Choosing one saves the settings, and it shows when their event comes.
 */
export function useAppearance() {
  const settings = useSettings()
  const systemDark = usePreferredDark()
  const scheme = computed<Scheme>(() => settings.ui?.scheme ?? atStart ?? 'System')
  const isDark = computed(() => showsDark(scheme.value, systemDark.value))

  async function choose(scheme: Scheme): Promise<void> {
    if (settings.current) await settings.save({ ...settings.current, scheme })
  }

  return {
    scheme,
    isDark,
    /** Whether it can be chosen yet: once the settings are known */
    ready: computed(() => settings.current !== null),
    choose,
    /** Light if it shows dark, dark otherwise */
    toggle: () => choose(isDark.value ? 'Light' : 'Dark'),
  }
}

/** Draws the UI light or dark, and again as it changes; App.vue does it once. */
export function applyAppearance(): void {
  const { scheme, isDark } = useAppearance()
  watchEffect(() => {
    document.documentElement.classList.toggle('dark', isDark.value)
    try {
      localStorage.setItem(schemeKey, scheme.value)
    } catch {
      // Private windows may keep nothing; the settings still say
    }
  })
}
