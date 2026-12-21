import type { components } from '../api/schema'
import { currentLocale, joinParts } from '../i18n'
import { bytes, duration, rate } from './format'
import { translatePlugin } from '../i18n/plugins'

export type EngineFact = components['schemas']['EngineFact']

// In the UI's language, as everything else it writes
const count = () => new Intl.NumberFormat(currentLocale(), { maximumFractionDigits: 0 })
const ratio = () => new Intl.NumberFormat(currentLocale(), { minimumFractionDigits: 2, maximumFractionDigits: 2 })

/** What a fact is, in the UI's language from its plugin's translations. */
export function factTitle(fact: EngineFact, pluginId: string | null | undefined): string {
  return translatePlugin(pluginId, `facts.${fact.key}.title`, fact.title)
}

/**
 * A fact's value as everything of its kind reads: sizes and speeds in decimal units, ratios to two places, how long in hours, minutes and seconds, a
 * text translated by its plugin where it has a translation.
 */
export function factValue(fact: EngineFact, pluginId?: string | null): string {
  const number = fact.number ?? 0
  switch (fact.kind) {
    case 'Count':
      return count().format(number)
    case 'Bytes':
      return bytes(number)
    case 'Rate':
      return rate(number)
    case 'Ratio':
      return ratio().format(number)
    case 'Duration':
      return duration(number)
    default:
      return fact.text ? translatePlugin(pluginId, `facts.${fact.key}.values.${fact.text}`, fact.text) : ''
  }
}

/**
 * Facts in a line: a transfer's row shows its first three, "Seeds 4 · Peers 12 · Ratio 0.42", and a plugin's row every
 * one its engines give about themselves, "Port 6881 · DHT nodes 312".
 */
export function factsLine(facts: readonly EngineFact[] | undefined, pluginId: string | null | undefined, most = 3): string {
  return joinParts(...(facts ?? []).slice(0, most).map((fact) => `${factTitle(fact, pluginId)} ${factValue(fact, pluginId)}`))
}
