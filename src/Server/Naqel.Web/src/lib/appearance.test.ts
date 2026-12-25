import { describe, expect, it } from 'vitest'
import { remembered, showsDark } from './appearance'

describe('the appearance', () => {
  it('shows dark when chosen, or when the system is dark and it follows it', () => {
    expect([showsDark('Dark', false), showsDark('Light', true), showsDark('System', true), showsDark('System', false)]).toEqual([true, false, true, false])
  })

  it('is remembered only when it reads as one', () => {
    expect(remembered('Dark')).toBe('Dark')
    expect(remembered('Dim')).toBeNull()
    expect(remembered('{"scheme":"Dark"}')).toBeNull()
    expect(remembered(null)).toBeNull()
  })
})
