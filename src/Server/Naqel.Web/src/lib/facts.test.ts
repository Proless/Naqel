import { describe, expect, it } from 'vitest'
import { engineIcon, factsLine, factValue, type EngineFact } from './facts'

// Numbers as the machine's language writes them, as the UI's are
const decimal = (value: number) => new Intl.NumberFormat(undefined, { maximumFractionDigits: 1 }).format(value)
const twoPlaces = (value: number) => new Intl.NumberFormat(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(value)

const fact = (kind: EngineFact['kind'], value: number | string, title = 'Fact'): EngineFact =>
  typeof value === 'string' ? { key: title, title, kind, text: value } : { key: title, title, kind, number: value }

describe("an engine's facts", () => {
  it('read as everything of their kind does', () => {
    expect(factValue(fact('Count', 12))).toBe('12')
    expect(factValue(fact('Bytes', 2_500_000))).toBe(`${decimal(2.5)} MB`)
    expect(factValue(fact('Rate', 1_500))).toBe(`${decimal(1.5)} KB/s`)
    expect(factValue(fact('Ratio', 0.4237))).toBe(twoPlaces(0.42))
    expect(factValue(fact('Ratio', 1))).toBe(twoPlaces(1))
    expect(factValue(fact('Text', '6881'))).toBe('6881')
  })

  it('show the first few in a row, in the order the engine gives them', () => {
    const facts = [fact('Count', 4, 'Seeds'), fact('Count', 12, 'Peers'), fact('Ratio', 0.42, 'Ratio'), fact('Bytes', 1e6, 'Uploaded')]
    expect(factsLine(facts)).toBe(`Seeds 4 · Peers 12 · Ratio ${twoPlaces(0.42)}`)
    expect(factsLine(facts, 1)).toBe('Seeds 4')
    expect(factsLine([])).toBe('')
    expect(factsLine(undefined)).toBe('')
  })

  it("give each engine Naqel knows its icon, and one to the others", () => {
    expect(engineIcon('bittorrent')).toBe('i-lucide-share-2')
    expect(engineIcon('naqel')).toBe('i-lucide-link')
    expect(engineIcon('someone-elses')).toBe('i-lucide-cpu')
  })
})
