import { usePreferredDark } from '@vueuse/core'
import { computed, watchEffect } from 'vue'
import { designs, showDesign } from '../designs'
import { appearanceKey, designById, remembered, showsDark, type Appearance } from '../lib/appearance'
import { useSettings } from '../stores/settings'

// What this browser showed last, until the settings arrive
function rememberedHere(): Appearance | null {
  try {
    return remembered(localStorage.getItem(appearanceKey))
  } catch {
    return null
  }
}
const atStart = rememberedHere()

/**
 * The design and scheme the UI is drawn in (ADR-0026): Naqel's settings, the same in every browser and the desktop
 * app's window, and what this browser showed last until they arrive. Choosing one saves the settings, and it shows
 * when their event comes.
 */
export function useAppearance() {
  const settings = useSettings()
  const systemDark = usePreferredDark()
  const appearance = computed<Appearance>(() =>
    settings.current
      ? { design: settings.current.design, scheme: settings.current.scheme }
      : (atStart ?? { design: designs[0]!.id, scheme: 'System' }),
  )
  const isDark = computed(() => showsDark(appearance.value.scheme, systemDark.value))

  async function choose(change: Partial<Appearance>): Promise<void> {
    if (settings.current) await settings.save({ ...settings.current, ...change })
  }

  return {
    appearance,
    isDark,
    /** Whether it can be chosen yet: once the settings are known */
    ready: computed(() => settings.current !== null),
    choose,
    /** Light if it shows dark, dark otherwise */
    toggle: () => choose({ scheme: isDark.value ? 'Light' : 'Dark' }),
  }
}

/** Draws the UI in its appearance, and again as it changes; App.vue does it once. */
export function applyAppearance(): void {
  const { appearance, isDark } = useAppearance()
  watchEffect(() => {
    showDesign(designById(appearance.value.design, designs))
    document.documentElement.classList.toggle('dark', isDark.value)
    try {
      localStorage.setItem(appearanceKey, JSON.stringify(appearance.value))
    } catch {
      // Private windows may keep nothing; the settings still say
    }
  })
}
