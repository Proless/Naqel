import { describe, expect, it } from 'vitest'
import { pluginMessages } from '../i18n/plugins'
import { factsLine, factTitle, factValue, type EngineFact } from './facts'
import { absoluteTime } from './format'

// Numbers as the machine's language writes them, as the UI's are
const decimal = (value: number) => new Intl.NumberFormat('en', { maximumFractionDigits: 1 }).format(value)
const twoPlaces = (value: number) => new Intl.NumberFormat('en', { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(value)
const share = (value: number) => new Intl.NumberFormat('en', { style: 'percent', maximumFractionDigits: 1 }).format(value)

const fact = (kind: EngineFact['kind'], value: number | string, title = 'Fact'): EngineFact =>
  typeof value === 'string' ? { key: title, title, kind, text: value } : { key: title, title, kind, number: value }

describe("an engine's facts", () => {
  it('read as everything of their kind does', () => {
    expect(factValue(fact('Count', 12))).toBe('12')
    expect(factValue(fact('Bytes', 2_500_000))).toBe(`${decimal(2.5)} MB`)
    expect(factValue(fact('Rate', 1_500))).toBe(`${decimal(1.5)} KB/s`)
    expect(factValue(fact('Rate', 0))).toBe('0 B/s')
    expect(factValue(fact('Ratio', 0.4237))).toBe(twoPlaces(0.42))
    expect(factValue(fact('Ratio', 1))).toBe(twoPlaces(1))
    expect(factValue(fact('Duration', 1151))).toBe('19 min 11 s')
    expect(factValue(fact('Text', '6881'))).toBe('6881')
    expect(factValue(fact('Percent', 0.5))).toBe(share(0.5))
    expect(factValue(fact('Percent', 0.4237))).toBe(share(0.423))
    // Nearly all isn't all
    expect(factValue(fact('Percent', 0.9999))).toBe(share(0.999))
    expect(factValue(fact('Percent', 1))).toBe(share(1))
    expect(factValue(fact('Time', 1_798_106_400))).toBe(absoluteTime(new Date('2026-12-24T10:00:00Z')))
  })

  it('show the first few in a row, in the order the engine gives them', () => {
    const facts = [fact('Count', 4, 'Seeds'), fact('Count', 12, 'Peers'), fact('Ratio', 0.42, 'Ratio'), fact('Bytes', 1e6, 'Uploaded')]
    expect(factsLine(facts, null)).toBe(`Seeds\u00a04 · Peers\u00a012 · Ratio\u00a0${twoPlaces(0.42)}`)
    expect(factsLine(facts, null, 1)).toBe('Seeds\u00a04')
    expect(factsLine([], null)).toBe('')
    expect(factsLine(undefined, null)).toBe('')
  })

  it("are in their plugin's translation where it has one, and in its English where not", () => {
    pluginMessages.value = { torrents: { 'facts.Seeds.title': 'Seeds!', 'facts.State.values.Off': 'Not on' } }
    try {
      const facts = [fact('Count', 4, 'Seeds'), fact('Count', 12, 'Peers')]
      expect(factsLine(facts, 'torrents')).toBe('Seeds!\u00a04 · Peers\u00a012')
      expect(factsLine(facts, 'someone-else')).toBe('Seeds\u00a04 · Peers\u00a012')
      expect(factTitle(fact('Text', 'Off', 'State'), 'torrents')).toBe('State')
      expect(factValue(fact('Text', 'Off', 'State'), 'torrents')).toBe('Not on')
      expect(factValue(fact('Text', 'On', 'State'), 'torrents')).toBe('On')
    } finally {
      pluginMessages.value = {}
    }
  })
})
