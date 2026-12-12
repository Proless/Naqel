import { describe, expect, it } from 'vitest'
import { flatten } from './nav'

describe('a side bar group', () => {
  it('lists the sections hanging from another right after it, one deeper', () => {
    const group = {
      label: 'Main',
      items: [
        { label: 'Transfers', icon: 'i', to: '/transfers', children: [{ label: 'BitTorrent', icon: 'i', to: '/transfers/bittorrent' }] },
        { label: 'Locations', icon: 'i', to: '/locations' },
      ],
    }
    expect(flatten(group).map(({ item, depth, parent }) => [item.label, depth, parent])).toEqual([
      ['Transfers', 0, true],
      ['BitTorrent', 1, false],
      ['Locations', 0, false],
    ])
  })

  it("doesn't call a section with no others below it a parent", () => {
    expect(flatten({ items: [{ label: 'Transfers', icon: 'i', to: '/transfers', children: [] }] })[0]!.parent).toBe(false)
  })
})
