import { ar as nuxtAr, de as nuxtDe, en as nuxtEn } from '@nuxt/ui/locale'
import { IntlMessageFormat } from 'intl-messageformat'
import { createI18n, type MessageCompiler, type MessageContext } from 'vue-i18n'
import ar from '../locales/ar.json'
import de from '../locales/de.json'
import en from '../locales/en.json'

/** A supported language: its name in itself, its text direction, and Nuxt UI's locale for it. */
export interface LanguageInfo {
  name: string
  dir: 'ltr' | 'rtl'
  ui: typeof nuxtEn
}

// The languages Naqel speaks (ADR-0027): their catalogs, ICU MessageFormat in JSON, translatePluginMessage by name. English is the
// source and the fallback; a message missing from another language shows in English.
const table = {
  en: { name: 'English', dir: 'ltr', ui: nuxtEn },
  ar: { name: 'العربية', dir: 'rtl', ui: nuxtAr },
  de: { name: 'Deutsch', dir: 'ltr', ui: nuxtDe },
} satisfies Record<string, LanguageInfo>

export type Language = keyof typeof table
export const languages: Record<Language, LanguageInfo> = table
export const supportedLanguages = Object.keys(languages) as Language[]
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
    const values = Object.fromEntries(Object.entries((context.values ?? {}) as Record<string, unknown>).map(([name, value]) => [name, typeof value === 'string' ? bidiIsolate(value) : value]))
    const text = format.format(values) as string
    return pseudo ? accented(text) : text
  }
}

export const i18n = createI18n({
  legacy: false,
  locale: 'en',
  fallbackLocale: 'en',
  messages: { en, ar, de },
  messageCompiler,
  // A missing key is a bug the tests find; the UI shows the key rather than a warning in the console
  missingWarn: false,
  fallbackWarn: false,
})

/** The language the UI is in now, for Intl's formats outside the catalog. */
export function currentLocale(): string {
  return i18n.global.locale.value
}

// Text with its own direction inside a line of another, such as a link or a path in Arabic, is isolated between FSI and
// PDI, so its neutral ends (the / of location://downloads/) stay with it; in a language written left to right, the text
// stays as it is
const firstStrongIsolate = '\u2068'
const popDirectionalIsolate = '\u2069'

/**
 * Wraps text, such as a link, a path or a name, in Unicode's first-strong isolate (FSI…PDI) when the UI is right to left,
 * so it keeps its own direction inside the sentence around it.
 */
export function bidiIsolate(text: string): string {
  const info = languages[currentLocale() as Language]
  return info?.dir === 'rtl' && text ? `${firstStrongIsolate}${text}${popDirectionalIsolate}` : text
}

/** Joins the parts of a line, such as a row's host, size and speed, with middle dots, each bidi-isolated; empty parts are left out. */
export function joinParts(...parts: (string | null | undefined | false)[]): string {
  return parts
    .filter((part): part is string => !!part)
    .map(bidiIsolate)
    .join(' · ')
}

/** Whether the catalogs have a message, such as for an error the server names. */
export function hasMessage(key: string): boolean {
  return i18n.global.te(key, 'en')
}

/** A message outside a component, such as in a store or src/lib. */
export function t(key: string, values?: Record<string, unknown>): string {
  return values ? i18n.global.t(key, values) : i18n.global.t(key)
}
