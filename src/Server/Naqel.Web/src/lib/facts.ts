import type { components } from '../api/schema'
import { currentLocale } from '../i18n'
import { bytes, rate } from './format'

export type EngineFact = components['schemas']['EngineFact']

// In the UI's language, as everything else it writes
const count = () => new Intl.NumberFormat(currentLocale(), { maximumFractionDigits: 0 })
const ratio = () => new Intl.NumberFormat(currentLocale(), { minimumFractionDigits: 2, maximumFractionDigits: 2 })

/** A fact's value as everything of its kind reads (ADR-0024): sizes and speeds in decimal units, ratios to two places. */
export function factValue(fact: EngineFact): string {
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
    default:
      return fact.text ?? ''
  }
}

/** The first few facts in a line, as a row shows them: "Seeds 4 · Peers 12 · Ratio 0.42". */
export function factsLine(facts: readonly EngineFact[] | undefined, most = 3): string {
  return (facts ?? [])
    .slice(0, most)
    .map((fact) => `${fact.title} ${factValue(fact)}`)
    .join(' · ')
}

/** An engine's icon: those of the engines Naqel knows, and one for the others, as icons are bundled with the UI. */
export function engineIcon(name: string): string {
  switch (name) {
    case 'naqel':
      return 'i-lucide-link'
    case 'bittorrent':
      return 'i-lucide-share-2'
    default:
      return 'i-lucide-cpu'
  }
}
