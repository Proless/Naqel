import { describe, expect, it } from 'vitest'
import { blocksOf, choose, chosenAgain, chosenAtFirst, chosenSize, chosenState, fieldsOf, itemsBlocks, itemsValue, leavesOf, tabsOf, type ItemsBlock, type PluginView, type ViewItem } from './views'

const size = (number: number) => ({ key: 'size', title: 'Size', kind: 'Bytes' as const, number, text: null })
const item = (id: string, bytes: number, children: ViewItem[] = [], chosen = true): ViewItem => ({ id, title: id, facts: [size(bytes)], children, chosen })
// An album: a folder of two files, one not chosen at first, and a file beside it
const album: ItemsBlock = { type: 'items', key: 'files', title: 'Files', items: [item('disc', 96, [item('0', 64), item('1', 32, [], false)]), item('2', 16)] }
const view = (blocks: unknown[]): PluginView => ({ title: null, image: '', imageType: null, facts: [], blocks: blocks as PluginView['blocks'], refreshOn: [] })

describe("a plugin's items to choose from", () => {
  it('chooses the items that hold none, as they are chosen at first', () => {
    expect(leavesOf(album.items).map((leaf) => leaf.id)).toEqual(['0', '1', '2'])
    expect(chosenAtFirst(album)).toEqual(['0', '2'])
  })

  it('chooses a folder with all it holds, and says when some of it is chosen', () => {
    const disc = album.items[0]!
    expect(chosenState(disc, new Set(['0']))).toBe('indeterminate')
    expect(chosenState(disc, new Set(['0', '1']))).toBe(true)
    expect(chosenState(disc, new Set(['2']))).toBe(false)
    expect(choose(album, ['2'], disc, true)).toEqual(['0', '1', '2'])
    expect(choose(album, ['0', '1', '2'], disc, false)).toEqual(['2'])
    expect(choose(album, ['2'], album.items[0]!.children[1]!, true)).toEqual(['1', '2'])
  })

  it("adds up the sizes of what's chosen", () => {
    expect(chosenSize(album, ['0', '2'])).toBe(80)
    expect(chosenSize(album, [])).toBe(0)
    expect(chosenSize({ ...album, items: [{ ...item('a', 1), facts: [] }] }, ['a'])).toBeNull()
  })

  it("sends what's chosen only where it isn't all", () => {
    expect(itemsValue(album, ['0', '1', '2'])).toBeUndefined()
    expect(itemsValue(album, ['0', '2'])).toBe('0,2')
  })

  it('keeps what was chosen when the plugin looks again, of what it still has', () => {
    expect(chosenAgain(album, ['1', '9'])).toEqual(['1'])
    // None of it is there any more: what the plugin chooses itself
    expect(chosenAgain(album, ['9'])).toEqual(['0', '2'])
    expect(chosenAgain(album, undefined)).toEqual(['0', '2'])
  })
})

describe("a plugin's view", () => {
  it('leaves out blocks of a kind it does not know, and takes the fields of all blocks of fields', () => {
    const fields = { type: 'fields', fields: [{ key: 'pace' }] }
    const shown = view([{ type: 'chart' }, fields, album, { type: 'fields', fields: [{ key: 'rate' }] }])
    expect(blocksOf(shown).map((block) => block.type)).toEqual(['fields', 'items', 'fields'])
    expect(fieldsOf(shown).map((field) => field.key)).toEqual(['pace', 'rate'])
    expect(blocksOf(null)).toEqual([])
  })

  it('takes the fields and items in its groups too', () => {
    const grouped = view([{ type: 'group', key: 'more', title: 'More', blocks: [{ type: 'fields', fields: [{ key: 'pace' }] }, album, { type: 'chart' }] }])
    expect(fieldsOf(grouped).map((field) => field.key)).toEqual(['pace'])
    expect(itemsBlocks(grouped)).toEqual([album])
    const group = blocksOf(grouped)[0]!
    expect(group.type === 'group' && group.blocks.map((block) => block.type)).toEqual(['fields', 'items'])
  })
})

describe("a running transfer's view", () => {
  const peers = { type: 'table', key: 'peers', title: 'Peers', columns: [], rows: [], empty: null }
  const facts = { type: 'facts', facts: [] }

  it('is a tab for each group, and the blocks in none with the transfer', () => {
    const { groups, rest } = tabsOf(view([{ type: 'group', key: 'peers', title: 'Peers', blocks: [peers] }, facts, { type: 'group', key: 'torrent', title: 'Torrent', blocks: [facts] }]))
    expect(groups.map((group) => group.key)).toEqual(['peers', 'torrent'])
    expect(rest).toEqual([facts])
    expect(tabsOf(null)).toEqual({ groups: [], rest: [] })
  })

  it('is only to look at: it leaves out fields and items, in its groups too', () => {
    const { groups, rest } = tabsOf(view([{ type: 'fields', fields: [{ key: 'pace' }] }, album, { type: 'group', key: 'peers', title: 'Peers', blocks: [peers, album] }]))
    expect(rest).toEqual([])
    expect(groups[0]!.blocks).toEqual([peers])
  })
})
