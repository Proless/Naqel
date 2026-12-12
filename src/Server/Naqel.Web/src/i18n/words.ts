import { IntlMessageFormat } from 'intl-messageformat'
import { shallowRef } from 'vue'
import { currentLocale, isolate, knows, t } from '.'

/**
 * What the plugins say, in the UI's language (ADR-0028): each loaded plugin's catalog, by plugin id, its messages by
 * key, as the server serves them for the language (`stores/words.ts` keeps them). Reactive, so what's worded from them
 * changes with the language.
 */
export const pluginWords = shallowRef<Record<string, Record<string, string>>>({})

// Each message compiled once per language
const compiled = new Map<string, IntlMessageFormat>()

function format(message: string, values: Record<string, unknown> | undefined): string {
  const locale = currentLocale()
  const id = `${locale}\u0000${message}`
  let formatter = compiled.get(id)
  if (!formatter) {
    formatter = new IntlMessageFormat(message, locale, undefined, { ignoreTag: true })
    compiled.set(id, formatter)
  }
  // A plugin says its arguments as text: a number goes to ICU as one, data is kept whole in its direction
  const args = Object.fromEntries(
    Object.entries(values ?? {}).map(([name, value]) => [name, typeof value === 'string' ? (/^-?\d+(\.\d+)?$/.test(value) ? Number(value) : isolate(value)) : value]),
  )
  return formatter.format(args) as string
}

/**
 * What a plugin says, in the UI's language: its catalog's message for `key` (`settings.port.title`), or, for Naqel's own
 * (no plugin), the web UI's `builtIn.<key>`; otherwise the English it sent. A message that isn't ICU shows the English.
 */
export function word(pluginId: string | null | undefined, key: string, english: string, values?: Record<string, unknown>): string {
  const message = pluginId ? pluginWords.value[pluginId]?.[key] : undefined
  if (message !== undefined) {
    try {
      return format(message, values)
    } catch {
      return english
    }
  }
  if (!pluginId && knows(`builtIn.${key}`)) {
    return t(`builtIn.${key}`, values)
  }
  return english
}

/**
 * A setting a plugin or a kind of storage defines, its title and description worded: `prefix` is where its words are,
 * `settings` for a plugin's own, `storageKinds.<kind>.settings` for a kind's.
 */
export function wordSetting<T extends { key: string; title: string; description?: string | null }>(definition: T, pluginId: string | null | undefined, prefix: string): T {
  return {
    ...definition,
    title: word(pluginId, `${prefix}.${definition.key}.title`, definition.title),
    description: definition.description == null ? definition.description : word(pluginId, `${prefix}.${definition.key}.description`, definition.description),
  }
}

/** A message a plugin may name by its key, such as a question's or a job's error: worded where it does, else its English. */
export function keyed(pluginId: string | null | undefined, key: string | null | undefined, english: string, values?: Record<string, unknown>): string {
  return key ? word(pluginId, key, english, values) : english
}
