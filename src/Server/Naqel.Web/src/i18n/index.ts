import { en as nuxtEn } from '@nuxt/ui/locale'
import { IntlMessageFormat } from 'intl-messageformat'
import { createI18n, type MessageCompiler, type MessageContext } from 'vue-i18n'
import en from '../locales/en.json'

/**
 * The languages Naqel speaks (ADR-0027): their catalogs, ICU MessageFormat in JSON, keyed by name. English is the
 * source and the fallback; a message missing from another language shows in English.
 */
export const languages = {
  // Each by its own name, which way it writes, and Nuxt UI's words for its components in it
  en: { name: 'English', dir: 'ltr', ui: nuxtEn },
} as const

export type Language = keyof typeof languages
export const spoken = Object.keys(languages) as Language[]
export type Messages = typeof en

// Pseudo-localization, for the browser tests (e2e/pseudo.spec.ts): with naqel-pseudo set in this browser, every message
// shows accented between ⟦ and ⟧, so any text without them came from somewhere other than the catalog
const pseudo = (() => {
  try {
    return localStorage.getItem('naqel-pseudo') === 'on'
  } catch {
    return false
  }
})()
const accents: Record<string, string> = { a: 'á', e: 'é', i: 'í', o: 'ó', u: 'ú', A: 'Á', E: 'É', I: 'Í', O: 'Ó', U: 'Ú', n: 'ñ', c: 'ç', s: 'š' }
const accented = (text: string) => `⟦${text.replace(/[aeiouAEIOUncs]/g, (letter) => accents[letter]!)}⟧`

// ICU messages, compiled by FormatJS rather than vue-i18n's own syntax, for CLDR's plurals and Intl's numbers and
// dates; each is compiled once per language and kept
const messageCompiler: MessageCompiler = (message, { locale, key }) => {
  // Every message in the catalogs is text; anything else shows as its key, which the catalog tests would have found
  if (typeof message !== 'string') {
    return () => key
  }
  const format = new IntlMessageFormat(message, locale, undefined, { ignoreTag: true })
  return (context: MessageContext) => {
    const text = format.format(context.values as Record<string, unknown>) as string
    return pseudo ? accented(text) : text
  }
}

export const i18n = createI18n({
  legacy: false,
  locale: 'en',
  fallbackLocale: 'en',
  messages: { en },
  messageCompiler,
  // A missing key is a bug the tests find; the UI shows the key rather than a warning in the console
  missingWarn: false,
  fallbackWarn: false,
})

/** The language the UI is in now, for Intl's formats outside the catalog. */
export function currentLocale(): string {
  return i18n.global.locale.value
}

/** Whether the catalogs have a message, such as for an error the server names. */
export function knows(key: string): boolean {
  return i18n.global.te(key, 'en')
}

/** A message outside a component, such as in a store or src/lib. */
export function t(key: string, values?: Record<string, unknown>): string {
  return values ? i18n.global.t(key, values) : i18n.global.t(key)
}
