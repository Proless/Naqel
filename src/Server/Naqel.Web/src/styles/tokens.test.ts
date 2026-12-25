import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import { describe, expect, it } from 'vitest'

const css = readFileSync(join(__dirname, 'tokens.css'), 'utf8')

/** The tokens the blocks of a selector set, by name. */
function tokensOf(selector: string): Record<string, string> {
  const blocks = css.split(`\n${selector} {`).slice(1)
  return Object.fromEntries(blocks.flatMap((block) => [...block.slice(0, block.indexOf('\n}')).matchAll(/^\s*(--[a-z0-9-]+):\s*([^;]+);/gm)].map((match) => [match[1]!, match[2]!])))
}
const light = tokensOf(':root')
const dark = tokensOf(':root.dark')
const drawn = /^--(color|shadow)-/

/** How light a colour written as #rrggbb is, as WCAG counts it. */
function luminance(colour: string): number {
  const [r, g, b] = [1, 3, 5].map((at) => parseInt(colour.slice(at, at + 2), 16) / 255).map((part) => (part <= 0.04045 ? part / 12.92 : ((part + 0.055) / 1.055) ** 2.4)) as [number, number, number]
  return 0.2126 * r + 0.7152 * g + 0.0722 * b
}
function contrast(one: string, other: string): number {
  const [low, high] = [luminance(one), luminance(other)].sort((a, b) => a - b) as [number, number]
  return (high + 0.05) / (low + 0.05)
}

// What's read, and what it's read on
const surfaces = ['page', 'side', 'raised', 'strip', 'muted'].map((name) => `--color-surface-${name}`)
const strips = ['--color-danger-strip', '--color-accent-strip', '--color-info-strip']
const legible: [text: string, on: string[]][] = [
  ['--color-text', [...surfaces, ...strips, '--color-accent-soft']],
  ['--color-text-muted', [...surfaces, ...strips, '--color-accent-soft']],
  ['--color-text-subtle', ['--color-surface-page', '--color-surface-raised', '--color-surface-strip']],
  ['--color-accent-strong', [...surfaces, '--color-accent-soft', '--color-accent-strip']],
  ['--color-on-accent', ['--color-accent', '--color-accent-hover', '--color-danger', '--color-inverted']],
  ['--color-success', ['--color-surface-page', '--color-surface-raised']],
  ['--color-warning', ['--color-surface-page', '--color-surface-raised', '--color-warning-soft']],
  ['--color-danger', ['--color-surface-page', '--color-surface-raised', '--color-danger-soft', '--color-danger-strip']],
  ['--color-info', ['--color-surface-page', '--color-surface-raised', '--color-info-soft', '--color-info-strip']],
]
// What's seen but not read: a field's edge, and how far something got
const visible: [mark: string, on: string[]][] = [
  ['--color-border-field', ['--color-surface-raised', '--color-surface-page']],
  ['--color-moving', ['--color-surface-raised', '--color-accent-strip', '--color-track']],
  ['--color-text-subtle', ['--color-track']],
  ['--color-danger', ['--color-track']],
]

describe('the colours', () => {
  it('each have a value in dark too, but for those made of others', () => {
    expect(Object.keys(light).filter((token) => drawn.test(token) && !light[token]!.includes('var(') && !(token in dark))).toEqual([])
    expect(Object.keys(dark).filter((token) => !(token in light))).toEqual([])
  })

  it.each([['light', light], ['dark', { ...light, ...dark }]] as const)('are legible in %s: 4.5 to 1 for text, 3 to 1 for marks', (_, tokens) => {
    const poor = (pairs: [string, string[]][], least: number) =>
      pairs.flatMap(([mark, on]) => on.map((under) => ({ mark, under, contrast: contrast(tokens[mark]!, tokens[under]!) }))).filter((pair) => !(pair.contrast >= least))
    expect(poor(legible, 4.5)).toEqual([])
    expect(poor(visible, 3)).toEqual([])
  })
})

describe('the tokens', () => {
  const sources = readdirSync(join(__dirname, '..'), { recursive: true, encoding: 'utf8' })
    .filter((path) => /\.(vue|css|ts)$/.test(path) && !path.endsWith('.test.ts'))
    .map((path) => readFileSync(join(__dirname, '..', path), 'utf8'))
    .join('\n')
  const all = new Set([...Object.keys(light), ...Object.keys(dark)])

  it('are each used, but for those Nuxt UI reads', () => {
    expect([...all].filter((token) => !token.startsWith('--ui-') && !new RegExp(`(var\\(|-\\(|:)${token}(?![\\w-])[),/ ]`).test(sources))).toEqual([])
  })

  it('exist where a component names one', () => {
    const set = new Set([...all, ...[...sources.matchAll(/(--[a-z0-9-]+)'?:/g)].map((match) => match[1]!)])
    // Tailwind's, Nuxt UI's and Reka UI's own
    const theirs = /^--(spacing|ui|reka|tw)(-|$)/
    expect([...new Set([...sources.matchAll(/(?:var\(|-\(|:)(--[a-z0-9-]+)[),]/g)].map((match) => match[1]!))].filter((token) => !set.has(token) && !theirs.test(token))).toEqual([])
  })
})
