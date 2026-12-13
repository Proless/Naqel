/**
 * The local-storage key of the language this browser last used, so the UI starts in it before the settings arrive, or
 * while they can't, such as on the sign-in page; index.html reads it too, for <html lang> and dir.
 */
export const languageStorageKey = 'naqel-language'

/** The stored language: its tag, and its text direction. */
export interface StoredLanguage {
  language: string
  dir: 'ltr' | 'rtl'
}

/**
 * The supported language to use: the one selected, else the browser's first supported one, each matched by its whole
 * tag or by its primary subtag (de-AT as de), else English.
 */
export function resolveLanguage(selected: string | null | undefined, browserLanguages: readonly string[], supported: readonly string[]): string {
  const match = (tag: string) => supported.find((language) => language === tag) ?? supported.find((language) => language === tag.split('-')[0])
  for (const tag of selected ? [selected] : browserLanguages) {
    const found = match(tag)
    if (found) return found
  }
  if (selected) {
    for (const tag of browserLanguages) {
      const found = match(tag)
      if (found) return found
    }
  }
  return supported.includes('en') ? 'en' : supported[0]!
}

/** Parses the stored language, or null when there's none or it isn't valid. */
export function parseStoredLanguage(text: string | null): StoredLanguage | null {
  try {
    const value = JSON.parse(text ?? 'null') as Partial<StoredLanguage> | null
    return value && typeof value.language === 'string' && (value.dir === 'ltr' || value.dir === 'rtl') ? { language: value.language, dir: value.dir } : null
  } catch {
    return null
  }
}
