import { describe, expect, it } from 'vitest'
import { designById, remembered, showsDark } from './appearance'

describe('the appearance', () => {
  it('shows dark when chosen, or when the system is dark and it follows it', () => {
    expect([showsDark('Dark', false), showsDark('Light', true), showsDark('System', true), showsDark('System', false)]).toEqual([true, false, true, false])
  })

  it('is remembered only when it reads as one', () => {
    expect(remembered('{"design":"plain","scheme":"Dark"}')).toEqual({ design: 'plain', scheme: 'Dark' })
    expect(remembered('{"design":"plain","scheme":"Dim"}')).toBeNull()
    expect(remembered('{"scheme":"Dark"}')).toBeNull()
    expect(remembered('dark')).toBeNull()
    expect(remembered(null)).toBeNull()
  })

  it("draws a design it doesn't know in its first", () => {
    const designs = [{ id: 'kufic' }, { id: 'plain' }]
    expect(designById('plain', designs).id).toBe('plain')
    expect(designById('neon', designs).id).toBe('kufic')
    expect(designById(undefined, designs).id).toBe('kufic')
  })
})
