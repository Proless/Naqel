import { afterEach, describe, expect, it } from 'vitest'
import { pluginMessages } from '../i18n/plugins'
import type { SettingDefinition } from './settings'
import {
  actionConfirm, actionLink, actionTitle, actionsFor, blocksOf, choose, chosenAgain, chosenAtFirst, chosenSize, chosenState, copiedText, defaultAction, fieldsOf, hasSingleContent, isPressed, itemsBlocks, itemsValue, leavesOf, rowNames, separableItems, tabsOf, viewDrafts, viewValues,
  type ItemsBlock, type PluginView, type ViewAction, type ViewItem,
} from './views'

const size = (number: number) => ({ key: 'size', title: 'Size', kind: 'Bytes' as const, number, text: null })
const item = (id: string, bytes: number, children: ViewItem[] = [], chosen = true): ViewItem => ({ id, title: id, facts: [size(bytes)], children, chosen, link: null, folder: '' })
// An album: a folder of two files, one not chosen at first, and a file beside it
const album: ItemsBlock = { type: 'items', key: 'files', title: 'Files', items: [item('disc', 96, [item('0', 64), item('1', 32, [], false)]), item('2', 16)], listSettings: [], hasMore: false }
const view = (blocks: unknown[]): PluginView => ({ title: null, image: '', imageType: null, facts: [], blocks: blocks as PluginView['blocks'], refreshOn: [] })
const button = (key: string, kind: ViewAction['kind'], url: string | null = null): ViewAction => ({ key, title: key, kind, url, confirm: null, copies: false })
const setting = (key: string, more: Partial<SettingDefinition> = {}): SettingDefinition => ({
  key, title: key, kind: 'Text', description: null, default: null, choices: [], choiceTitles: {}, choiceFacts: {}, multiple: false, visibleWhen: null, required: false, multiline: false, group: null, advanced: false, isAddress: false, ...more,
})

afterEach(() => {
  pluginMessages.value = {}
})

describe('items that can have a transfer each', () => {
  const linked = (items: ViewItem[]): ViewItem[] => items.map((each) => ({ ...each, link: `https://example.test/${each.id}`, children: linked(each.children) }))

  it('are several, each with a link of its own, in folders too', () => {
    const files = { ...album, items: linked(album.items) }
    expect(separableItems(view([{ type: 'text', text: 'x', key: null, arguments: {} }, files]))).toBe(files)
    // A torrent's files have no links, one is one transfer anyway, and one without a link would be left out unseen
    expect(separableItems(view([album]))).toBeUndefined()
    expect(separableItems(view([{ ...album, items: linked([item('only', 1)]) }]))).toBeUndefined()
    expect(separableItems(view([{ ...album, items: [...linked(album.items), item('3', 1)] }]))).toBeUndefined()
    expect(separableItems(null)).toBeUndefined()
  })
})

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

  it("has a group's title say what's in it where that's one thing, whatever is said about it", () => {
    const text = { type: 'text', text: 'Showing the newest 200 of 201.', key: null, arguments: {} }
    const blocks = (...some: object[]) => blocksOf(view(some))
    expect(hasSingleContent(blocks(peers))).toBe(true)
    expect(hasSingleContent(blocks(peers, text))).toBe(true)
    expect(hasSingleContent(blocks(peers, facts))).toBe(false)
    expect(hasSingleContent(blocks(text))).toBe(false)
  })

  it('is only to look at: it leaves out fields and items, in its groups too', () => {
    const { groups, rest } = tabsOf(view([{ type: 'fields', fields: [{ key: 'pace' }] }, album, { type: 'group', key: 'peers', title: 'Peers', blocks: [peers, album] }]))
    expect(rest).toEqual([])
    expect(groups[0]!.blocks).toEqual([peers])
  })
})

describe("a view's buttons, a page's or a prompt's", () => {
  it('are worded under the key its words are', () => {
    pluginMessages.value = { 'Naqel.Plugin.Example': { 'pages.search.actions.download.title': 'Herunterladen', 'prompts.quality.actions.download.title': 'Laden' } }
    expect(actionTitle('Naqel.Plugin.Example', 'pages.search', button('download', 'Secondary'))).toBe('Herunterladen')
    expect(actionTitle('Naqel.Plugin.Example', 'prompts.quality', button('download', 'Secondary'))).toBe('Laden')
    expect(actionTitle('Naqel.Plugin.Example', 'pages.other', button('download', 'Secondary'))).toBe('download')
  })

  it("say what to know before one that asks first, in the plugin's words", () => {
    pluginMessages.value = { 'Naqel.Plugin.RealDebrid': { 'pages.account.actions.delete.confirm': 'Es ist dann weg.' } }
    const remove = { ...button('delete', 'Danger'), confirm: "It's gone then." }
    expect(actionConfirm('Naqel.Plugin.RealDebrid', 'pages.account', remove)).toBe('Es ist dann weg.')
    expect(actionConfirm(null, 'pages.account', remove)).toBe("It's gone then.")
    expect(actionConfirm('Naqel.Plugin.RealDebrid', 'pages.account', button('add', 'Secondary'))).toBeNull()
  })

  it('are pressed for the rows they were, and no others', () => {
    const pressed = { action: 'delete', rows: ['b', 'a'] }
    expect(isPressed(pressed, 'delete', new Set(['a', 'b']))).toBe(true)
    expect(isPressed(pressed, 'add', new Set(['a', 'b']))).toBe(false)
    expect(isPressed(pressed, 'delete', new Set(['a', 'c']))).toBe(false)
    expect(isPressed(pressed, 'delete', new Set())).toBe(false)
    expect(isPressed({ action: 'search', rows: [] }, 'search', new Set())).toBe(true)
    expect(isPressed(null, 'delete', new Set())).toBe(false)
  })

  it('name the rows they ask about by their first cells, in groups too', () => {
    const row = (id: string, text: string | null) => ({ id, cells: [{ number: null, text }], image: '', imageType: null })
    const table = { type: 'table', key: 'entries', title: 'Entries', columns: [], rows: [row('a', 'Album'), row('b', 'Film'), row('c', null)], empty: null, actions: [], selectable: true }
    expect(rowNames(view([{ type: 'group', key: 'all', title: 'All', blocks: [table] }]), ['c', 'a', 'gone'])).toEqual(['Album', 'c'])
  })

  it('copy the texts of their rows, a line each, and are left out where there are none', () => {
    const row = (id: string, copyTexts: Record<string, string>) => ({ id, cells: [], image: '', imageType: null, copyTexts })
    const rows = [row('a', { copy: 'https://a.example/' }), row('b', {}), row('c', { copy: 'https://c.example/' })]
    const copy = { ...button('copy', 'Secondary'), copies: true }
    const add = button('add', 'Secondary')
    const table = { type: 'table', key: 'entries', title: 'Entries', columns: [], rows, empty: null, actions: [add, copy], selectable: true }
    expect(actionsFor([add, copy], [rows[0]!])).toEqual([add, copy])
    expect(actionsFor([add, copy], [rows[1]!])).toEqual([add])
    expect(actionsFor([add, copy], rows)).toEqual([add, copy])
    expect(copiedText(view([{ type: 'group', key: 'all', title: 'All', blocks: [table] }]), copy, ['c', 'b', 'a'])).toBe('https://a.example/\nhttps://c.example/')
  })

  it('press the first primary one for Enter, in a group too, but one that opens a page', () => {
    const search = button('search', 'Primary')
    expect(defaultAction(view([{ type: 'actions', actions: [button('clear', 'Secondary')] }]))).toBeUndefined()
    expect(
      defaultAction(view([{ type: 'actions', actions: [button('clear', 'Secondary'), button('site', 'Primary', 'https://example.test/')] }, { type: 'group', key: 'find', title: 'Find', blocks: [{ type: 'actions', actions: [search] }] }])),
    ).toEqual(search)
    expect(defaultAction(null)).toBeUndefined()
  })

  it('open only web pages', () => {
    expect(actionLink(button('site', 'Secondary', 'https://example.test/sign-in'))).toBe('https://example.test/sign-in')
    expect(actionLink(button('site', 'Secondary', 'HTTP://example.test/'))).toBe('HTTP://example.test/')
    expect(actionLink(button('site', 'Secondary', 'javascript:alert(1)'))).toBeNull()
    expect(actionLink(button('site', 'Secondary', 'file:///etc/passwd'))).toBeNull()
    expect(actionLink(button('search', 'Primary'))).toBeNull()
  })
})

describe("a view's fields, a page's or a prompt's", () => {
  it('are in its words, and keep what was typed when the page answers again, where it can still be', () => {
    pluginMessages.value = { 'Naqel.Plugin.Example': { 'pages.search.fields.query.title': 'Suchen nach' } }
    const first = viewDrafts([setting('query'), setting('count', { kind: 'Number', default: '20' })], 'Naqel.Plugin.Example', 'pages.search')
    expect(first.map((draft) => [draft.definition.title, draft.value])).toEqual([
      ['Suchen nach', ''],
      ['count', '20'],
    ])

    first[0]!.value = 'cats'
    first[1]!.value = '30'
    const again = viewDrafts([setting('query', { default: 'dogs' }), setting('count', { kind: 'Number', default: '20' })], 'Naqel.Plugin.Example', 'pages.search', first)
    expect(again.map((draft) => draft.value)).toEqual(['cats', '30'])
    // What wasn't typed follows the page, and what can't be any more doesn't stay
    const later = viewDrafts([setting('query', { default: 'dogs' }), setting('count', { kind: 'Number', default: '20' })], 'Naqel.Plugin.Example', 'pages.search', [
      { ...first[0]!, value: '' },
      { ...first[1]!, value: 'many' },
    ])
    expect(later.map((draft) => draft.value)).toEqual(['dogs', '20'])
  })

  it("are sent with what's chosen of its items, every block's, even all of it", () => {
    const drafts = viewDrafts([setting('query'), setting('empty')], null, 'pages.search')
    drafts[0]!.value = 'cats'
    const items = view([{ type: 'items', key: 'videos', title: 'Videos', items: [{ id: '1', title: 'One', facts: [], children: [], chosen: true }] }])
    expect(viewValues(drafts, items, { videos: ['1'] })).toEqual({ query: 'cats', videos: '1' })
    expect(viewValues(drafts, items, {})).toEqual({ query: 'cats', videos: '' })
  })
})
