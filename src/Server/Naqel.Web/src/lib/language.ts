/**
 * Where this browser remembers the language last spoken, only to start in it before the settings arrive, or while they
 * can't, such as on the sign-in page; index.html reads it too, for <html lang> and dir.
 */
export const languageKey = 'naqel-language'

/** What's remembered: the language spoken, and which way it writes. */
export interface RememberedLanguage {
  language: string
  dir: 'ltr' | 'rtl'
}

/**
 * The language to speak, of those Naqel speaks: the one chosen, else the browser's first that's spoken, each by its
 * whole tag or by its language alone (de-AT as de), else English.
 */
export function resolveLanguage(chosen: string | null | undefined, browser: readonly string[], spoken: readonly string[]): string {
  const match = (tag: string) => spoken.find((language) => language === tag) ?? spoken.find((language) => language === tag.split('-')[0])
  for (const tag of chosen ? [chosen] : browser) {
    const found = match(tag)
    if (found) return found
  }
  if (chosen) {
    for (const tag of browser) {
      const found = match(tag)
      if (found) return found
    }
  }
  return spoken.includes('en') ? 'en' : spoken[0]!
}

/** The language remembered, or null when there's none or it's not one. */
export function rememberedLanguage(text: string | null): RememberedLanguage | null {
  try {
    const value = JSON.parse(text ?? 'null') as Partial<RememberedLanguage> | null
    return value && typeof value.language === 'string' && (value.dir === 'ltr' || value.dir === 'rtl') ? { language: value.language, dir: value.dir } : null
  } catch {
    return null
  }
}
