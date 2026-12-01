import { useDark, useToggle } from '@vueuse/core'

/** The key the theme is kept under; index.html reads it too, so the page starts in the right theme. */
export const themeKey = 'naqel-theme'

/**
 * Light or dark: as the system is, until the user picks one, which is kept in this browser. Sets data-theme on <html>,
 * which the tokens follow.
 */
export function useTheme() {
  const isDark = useDark({ attribute: 'data-theme', valueDark: 'dark', valueLight: 'light', storageKey: themeKey })
  return { isDark, toggle: useToggle(isDark) }
}
