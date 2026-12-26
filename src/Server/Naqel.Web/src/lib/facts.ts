import type { components } from '../api/schema'
import { currentLocale, joinParts, t } from '../i18n'
import { absoluteTime, bytes, count, duration } from './format'
import { translatePlugin } from '../i18n/plugins'

export type EngineFact = components['schemas']['EngineFact']
export type FactKind = components['schemas']['FactKind']

// In the UI's language, as everything else it writes
const ratio = () => new Intl.NumberFormat(currentLocale(), { minimumFractionDigits: 2, maximumFractionDigits: 2 })
const percent = () => new Intl.NumberFormat(currentLocale(), { style: 'percent', maximumFractionDigits: 1 })

/** What a fact is, in the UI's language from its plugin's translations. */
export function factTitle(fact: EngineFact, pluginId: string | null | undefined): string {
  return translatePlugin(pluginId, `facts.${fact.key}.title`, fact.title)
}

/**
 * A fact's value as everything of its kind reads: sizes and speeds in decimal units, ratios to two places, how long in hours, minutes and seconds, a
 * share as a percentage, a moment in the user's own time, a text translated by its plugin where it has a translation.
 */
export function factValue(fact: EngineFact, pluginId?: string | null): string {
  return valueOf(fact.kind, fact.number, fact.text, pluginId, `facts.${fact.key}.values`)
}

/**
 * A number or a text of a kind as a fact of it reads, a text from `values.<text>` in its plugin's catalog, as a
 * table's cells are. A share is rounded down, so what's nearly whole doesn't read as whole.
 */
export function valueOf(kind: FactKind, number: number | null | undefined, text: string | null | undefined, pluginId: string | null | undefined, values: string): string {
  const value = number ?? 0
  switch (kind) {
    case 'Count':
      return count(value)
    case 'Bytes':
      return bytes(value)
    case 'Rate':
      // None is a speed too, such as a peer's that sends nothing
      return t('units.perSecond', { size: bytes(value) })
    case 'Ratio':
      return ratio().format(value)
    case 'Duration':
      return duration(value)
    case 'Time':
      return absoluteTime(new Date(value * 1000))
    case 'Percent':
      return percent().format(Math.floor(value * 1000 + 1e-9) / 1000)
    default:
      return text ? translatePlugin(pluginId, `${values}.${text}`, text) : ''
  }
}

/**
 * Facts in a line: a transfer's row shows its first three, "Seeds 4 · Peers 12 · Ratio 0.42", and a plugin's row every
 * one its engines give about themselves, "Port 6881 · DHT nodes 312". A line never ends between a fact's last word and its
 * value.
 */
export function factsLine(facts: readonly EngineFact[] | undefined, pluginId: string | null | undefined, most = 3): string {
  return joinParts(...(facts ?? []).slice(0, most).map((fact) => `${factTitle(fact, pluginId)}\u00a0${factValue(fact, pluginId)}`))
}
