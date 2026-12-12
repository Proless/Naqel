import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import { describe, expect, it } from 'vitest'
import { designTokens, schemeTokens } from './contract'
import { designs } from './index'

/** The custom properties a block of a stylesheet sets, by its selector exactly. */
function tokensIn(css: string, selector: string): string[] {
  const start = css.indexOf(`${selector} {`)
  if (start < 0) return []
  const body = css.slice(start + selector.length + 2, css.indexOf('\n}', start))
  return [...body.matchAll(/^\s*(--[a-z0-9-]+)\s*:/gm)].map((match) => match[1]!)
}

const contract = new Set<string>([...schemeTokens, ...designTokens])

describe.each(designs.map((design) => [design.id]))('the %s design', (id) => {
  const css = readFileSync(join(__dirname, id, 'tokens.css'), 'utf8')
  const light = tokensIn(css, `:root[data-design='${id}']`)
  const dark = tokensIn(css, `:root[data-design='${id}'].dark`)

  it('gives every token of the contract a value in light', () => {
    expect([...contract].filter((token) => !light.includes(token))).toEqual([])
  })

  it('gives every colour and shadow a value of its own in dark', () => {
    expect(schemeTokens.filter((token) => !dark.includes(token))).toEqual([])
  })

  it('sets nothing the contract doesn’t name, in either', () => {
    expect([...light, ...dark].filter((token) => !contract.has(token))).toEqual([])
  })

  it('sets the tokens shared by both schemes once, in light', () => {
    expect(dark.filter((token) => (designTokens as readonly string[]).includes(token))).toEqual([])
  })
})

describe('the designs', () => {
  it('have folders of their own names, each once', () => {
    const ids = designs.map((design) => design.id)
    expect(new Set(ids).size).toBe(ids.length)
    for (const id of ids) expect(id).toMatch(/^[a-z][a-z0-9-]*$/)
  })
})

describe("the designs' swatches", () => {
  it('are their own page, side bar and accent in light', () => {
    for (const design of designs) {
      const css = readFileSync(join(__dirname, design.id, 'tokens.css'), 'utf8')
      const light = css.slice(0, css.indexOf('.dark {'))
      const value = (token: string) => new RegExp(`${token}:\\s*([^;]+);`).exec(light)?.[1]?.trim()
      expect(design.swatches, design.id).toEqual([value('--color-surface-page'), value('--color-nav'), value('--color-accent')])
    }
  })
})
