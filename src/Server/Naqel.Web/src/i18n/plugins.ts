import { IntlMessageFormat } from 'intl-messageformat'
import { shallowRef } from 'vue'
import { bidiIsolate, currentLocale, hasMessage, t } from '.'
import { bytes } from '../lib/format'

/**
 * The plugins' translations into the UI's language: each loaded plugin's catalog, by plugin id, its messages
 * by key, as the server serves them for the language (`stores/pluginMessages.ts` loads them). Reactive, so what's
 * translated from them changes with the language.
 */
export const pluginMessages = shallowRef<Record<string, Record<string, string>>>({})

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
  // A plugin sends its arguments as text: a number goes to ICU as one, other text is isolated in its own direction
  const args = Object.fromEntries(
    Object.entries(values ?? {}).map(([name, value]) => [
      name,
      typeof value === 'string' ? (/^-?\d+(\.\d+)?$/.test(value) ? Number(value) : bidiIsolate(value)) : value,
    ]),
  )
  return formatter.format(args) as string
}

/**
 * Translates text a plugin sent: its catalog's message for `key` (`settings.port.title`); for Naqel's own (no plugin),
 * the web UI's `builtIn.<key>`; otherwise `fallback`, the English the server sent. A message that isn't valid ICU falls
 * back too.
 */
export function translatePlugin(pluginId: string | null | undefined, key: string, fallback: string, values?: Record<string, unknown>): string {
  const message = pluginId ? pluginMessages.value[pluginId]?.[key] : undefined
  if (message !== undefined) {
    try {
      return format(message, values)
    } catch {
      return fallback
    }
  }
  if (!pluginId && hasMessage(`builtIn.${key}`)) {
    return t(`builtIn.${key}`, values)
  }
  return fallback
}

/**
 * Translates a setting's title and description, and its choices' titles (`choiceTitles`, each the English the plugin
 * gave or else the value). `prefix` is where its keys are: `settings` for a plugin's own settings,
 * `storageKinds.<kind>.settings` for a kind of storage's, `entryKinds.<kind>.settings` for a kind of entry's.
 */
export function translateSetting<
  T extends { key: string; title: string; description?: string | null; choices?: string[]; choiceTitles?: Record<string, string> },
>(definition: T, pluginId: string | null | undefined, prefix: string): T {
  // Also a name for a value it doesn't list, as a choice that depends on a link has none until it's looked at
  const choices = [...new Set([...(definition.choices ?? []), ...Object.keys(definition.choiceTitles ?? {})])]
  return {
    ...definition,
    title: translatePlugin(pluginId, `${prefix}.${definition.key}.title`, definition.title),
    description:
      definition.description == null ? definition.description : translatePlugin(pluginId, `${prefix}.${definition.key}.description`, definition.description),
    ...(choices.length > 0
      ? {
          choiceTitles: Object.fromEntries(
            choices.map((choice) => [choice, translatePlugin(pluginId, `${prefix}.${definition.key}.choices.${choice}`, definition.choiceTitles?.[choice] ?? choice)]),
          ),
        }
      : {}),
  }
}

// The messages whose values are sizes. The server sends those in bytes, which are written here as everywhere else
const ofSizes = /^naqel\.(disk|workFolder)\.(full|tooLarge)$/
const sizesOf = (values: Record<string, unknown> | undefined) => Object.fromEntries(Object.entries(values ?? {}).map(([name, value]) => [name, bytes(Number(value))]))

/** Translates a message a plugin may name by key, such as a prompt or a transfer's error; without a key, `fallback`. */
export function translatePluginMessage(pluginId: string | null | undefined, key: string | null | undefined, fallback: string, values?: Record<string, unknown>): string {
  // Naqel's own words, such as why a transfer waits for its location, whatever engine runs it
  if (key?.startsWith('naqel.')) return translatePlugin(null, key, fallback, ofSizes.test(key) ? sizesOf(values) : values)
  return key ? translatePlugin(pluginId, key, fallback, values) : fallback
}
