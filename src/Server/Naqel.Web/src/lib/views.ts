import type { Complete } from '../api/client'
import type { components } from '../api/schema'
import { translatePlugin, translateSetting } from '../i18n/plugins'
import { draftOf, isChanged, settingError, valuesOf, type SettingDefinition, type SettingDraft } from './settings'

/**
 * What a plugin shows, as data: a head (a title, a picture, facts) and blocks below it, which say what they are and
 * never how they look. Blocks of a kind the UI doesn't know are left out.
 */
export type PluginView = Complete<components['schemas']['PluginView']>
export type ViewBlock = Complete<components['schemas']['ViewBlock']>
export type TextBlock = Complete<components['schemas']['ViewBlockTextBlock']>
export type NoticeBlock = Complete<components['schemas']['ViewBlockNoticeBlock']>
export type FactsBlock = Complete<components['schemas']['ViewBlockFactsBlock']>
export type FieldsBlock = Complete<components['schemas']['ViewBlockFieldsBlock']>
export type ItemsBlock = Complete<components['schemas']['ViewBlockItemsBlock']>
export type ViewItem = Complete<components['schemas']['ViewItem']>
export type TableBlock = Complete<components['schemas']['ViewBlockTableBlock']>
export type TableColumn = Complete<components['schemas']['TableColumn']>
export type TableRow = Complete<components['schemas']['TableRow']>
export type TableCell = Complete<components['schemas']['TableCell']>
export type GroupBlock = Complete<components['schemas']['ViewBlockGroupBlock']>
export type ActionsBlock = Complete<components['schemas']['ViewBlockActionsBlock']>
export type ViewAction = Complete<components['schemas']['ViewAction']>

/** The kinds of block this UI draws in a link's view; a page's and a prompt's have buttons too (`interactiveBlocks`). */
export const knownBlocks = ['text', 'notice', 'facts', 'fields', 'items', 'table', 'group'] as const

/** The kinds a view with buttons draws, a page's or a prompt's: all a link's view does, and buttons. */
export const interactiveBlocks = [...knownBlocks, 'actions'] as const

/** The kinds a running transfer's view draws: it's to look at, so nothing to fill in or choose. */
export const lookingBlocks = ['text', 'notice', 'facts', 'table', 'group'] as const

/** The blocks this UI draws of these kinds, in order, in groups too. */
export function blocksOf(view: PluginView | null | undefined, kinds: readonly string[] = knownBlocks): ViewBlock[] {
  return shown(view?.blocks ?? [], kinds)
}

function shown(blocks: readonly ViewBlock[], kinds: readonly string[]): ViewBlock[] {
  return blocks.filter((block) => kinds.includes(block.type)).map((block) => (block.type === 'group' ? { ...block, blocks: shown(block.blocks, kinds) } : block))
}

// Every block, those in groups where they are
function everyBlock(blocks: readonly ViewBlock[]): ViewBlock[] {
  return blocks.flatMap((block) => (block.type === 'group' ? [block, ...everyBlock(block.blocks)] : [block]))
}

/** The fields the view asks for, from all its blocks of fields, in groups too, in order. */
export function fieldsOf(view: PluginView | null | undefined): FieldsBlock['fields'] {
  return everyBlock(blocksOf(view)).flatMap((block) => (block.type === 'fields' ? block.fields : []))
}

/** The view's blocks of items to choose from, in groups too. */
export function itemsBlocks(view: PluginView | null | undefined): ItemsBlock[] {
  return everyBlock(blocksOf(view)).filter((block): block is ItemsBlock => block.type === 'items')
}

/**
 * A running transfer's view as tabs: a tab for each of its groups, such as a torrent's peers, and the blocks in none,
 * which go with the transfer's own.
 */
export function tabsOf(view: PluginView | null | undefined): { groups: GroupBlock[]; rest: ViewBlock[] } {
  const blocks = blocksOf(view, lookingBlocks)
  return {
    groups: blocks.filter((block): block is GroupBlock => block.type === 'group'),
    rest: blocks.filter((block) => block.type !== 'group'),
  }
}

/** Whether one thing with a title is among a group's blocks, but for texts and notices, so the group's title says what it is. */
export function hasSingleContent(blocks: readonly ViewBlock[]): boolean {
  return blocks.filter((block) => block.type !== 'text' && block.type !== 'notice').length === 1
}

/** The items that hold none, under these, in order: what's chosen. */
export function leavesOf(items: readonly ViewItem[]): ViewItem[] {
  return items.flatMap((item) => (item.children.length > 0 ? leavesOf(item.children) : [item]))
}

/** The ids of what's chosen to begin with. */
export function chosenAtFirst(block: ItemsBlock): string[] {
  return leavesOf(block.items).filter((item) => item.chosen).map((item) => item.id)
}

/**
 * What's chosen of a block looked at again: what was before, of the items it still has, unless that's none of them,
 * which starts from what it chooses itself.
 */
export function chosenAgain(block: ItemsBlock, before: readonly string[] | undefined): string[] {
  const ids = new Set(leavesOf(block.items).map((item) => item.id))
  const kept = (before ?? []).filter((id) => ids.has(id))
  return kept.length > 0 ? kept : chosenAtFirst(block)
}

/** Whether an item is chosen: all it holds, some of it or none. */
export function chosenState(item: ViewItem, chosen: ReadonlySet<string>): boolean | 'indeterminate' {
  const leaves = leavesOf([item])
  const count = leaves.filter((leaf) => chosen.has(leaf.id)).length
  return count === 0 ? false : count === leaves.length ? true : 'indeterminate'
}

/** What's chosen once an item is chosen or not, with all it holds, in the block's order. */
export function choose(block: ItemsBlock, chosen: readonly string[], item: ViewItem, on: boolean): string[] {
  const changed = new Set(leavesOf([item]).map((leaf) => leaf.id))
  const now = new Set(chosen)
  changed.forEach((id) => (on ? now.add(id) : now.delete(id)))
  return leavesOf(block.items).map((leaf) => leaf.id).filter((id) => now.has(id))
}

/** How big what's chosen is, from the items' sizes (facts of bytes), or null where they don't say. */
export function chosenSize(block: ItemsBlock, chosen: readonly string[]): number | null {
  const sized = leavesOf(block.items).filter((item) => item.facts.some((fact) => fact.kind === 'Bytes'))
  if (sized.length === 0) return null
  const set = new Set(chosen)
  return sized.filter((item) => set.has(item.id)).reduce((sum, item) => sum + (item.facts.find((fact) => fact.kind === 'Bytes')!.number ?? 0), 0)
}

/** What's sent for a block: the ids chosen, or nothing while all are, as that's what's done without a choice. */
export function itemsValue(block: ItemsBlock, chosen: readonly string[]): string | undefined {
  return chosen.length === leavesOf(block.items).length ? undefined : chosen.join(',')
}

/**
 * The view's items of which each can have a transfer of its own, as a playlist's videos can, instead of one for all: several,
 * each with a link to it alone.
 */
export function separableItems(view: PluginView | null | undefined): ItemsBlock | undefined {
  return itemsBlocks(view).find((block) => {
    const items = leavesOf(block.items)
    return items.length > 1 && items.every((item) => item.link)
  })
}

/**
 * A button's title in its plugin's words, under the key its view's words are (`prefix`): a page's `pages.<page>`, or a
 * prompt's key, then `.actions.<key>.title`.
 */
export function actionTitle(pluginId: string | null, prefix: string, action: ViewAction): string {
  return translatePlugin(pluginId, `${prefix}.actions.${action.key}.title`, action.title)
}

/** What to know before a button does it, in its plugin's words, for one that asks first, or null. */
export function actionConfirm(pluginId: string | null, prefix: string, action: ViewAction): string | null {
  return action.confirm ? translatePlugin(pluginId, `${prefix}.actions.${action.key}.confirm`, action.confirm) : null
}

/** The buttons of a table that can be pressed for these rows: one that copies only where one of them has a text for it. */
export function actionsFor(actions: readonly ViewAction[], rows: readonly TableRow[]): ViewAction[] {
  return actions.filter((action) => !action.copies || rows.some((row) => row.copyTexts[action.key]))
}

/** What a button that copies has the clipboard hold: the texts of its rows for it, in the table's order, a line each. */
export function copiedText(view: PluginView | null | undefined, action: ViewAction, ids: readonly string[]): string {
  return rowsOf(view, ids).flatMap((row) => row.copyTexts[action.key] ?? []).join('\n')
}

/** A button pressed: its key, and the rows of a table it's for, or none. */
export interface Pressed {
  action: string
  rows: string[]
}

/** Whether a button pressed is the one of these rows, in whatever order. */
export function isPressed(pressed: Pressed | null | undefined, action: string, rows: ReadonlySet<string>): boolean {
  return pressed?.action === action && pressed.rows.length === rows.size && pressed.rows.every((row) => rows.has(row))
}

/** What a table's rows are called, by their ids: the text of each one's first cell, in the table's order, for the ids a view has. */
export function rowNames(view: PluginView | null | undefined, ids: readonly string[]): string[] {
  return rowsOf(view, ids).map(rowName)
}

function rowsOf(view: PluginView | null | undefined, ids: readonly string[]): TableRow[] {
  const asked = new Set(ids)
  return everyBlock(blocksOf(view)).flatMap((block) => (block.type === 'table' ? block.rows.filter((row) => asked.has(row.id)) : []))
}

/** What a row is about: its first cell's text. */
export function rowName(row: TableRow): string {
  return row.cells[0]?.text ?? row.id
}

/** How a button looks, by its kind. */
export const actionLooks = { Primary: 'primary', Secondary: 'secondary', Danger: 'danger' } as const

/** The page a button opens instead of being pressed, if it's a web page; anything else isn't opened. */
export function actionLink(action: ViewAction): string | null {
  return action.url && /^https?:\/\//i.test(action.url) ? action.url : null
}

/** The button that Enter in a field presses: the first primary one of the view's, in groups too, that opens no page. */
export function defaultAction(view: PluginView | null | undefined): ViewAction | undefined {
  const every = (blocks: readonly ViewBlock[]): ViewAction[] =>
    blocks.flatMap((block) => (block.type === 'actions' ? block.actions : block.type === 'group' ? every(block.blocks) : []))
  return every(blocksOf(view, interactiveBlocks)).find((action) => action.kind === 'Primary' && !action.url)
}

/**
 * The fields of a view with buttons, in its plugin's words (`<prefix>.fields.<key>`), each from its default, or what
 * was typed in it before where it's still there and that can be.
 */
export function viewDrafts(definitions: readonly SettingDefinition[], pluginId: string | null, prefix: string, before: readonly SettingDraft[] = []): SettingDraft[] {
  return definitions.map((definition) => {
    const draft = draftOf(translateSetting(definition, pluginId, `${prefix}.fields`))
    const typed = before.find((each) => each.definition.key === definition.key)
    const kept = typed && isChanged(typed) ? { ...draft, value: typed.value } : draft
    return settingError(kept) && !settingError(draft) ? draft : kept
  })
}

/** What's sent with a button: what's typed in the fields that show, and what's chosen of each block of items, by key. */
export function viewValues(drafts: readonly SettingDraft[], view: PluginView | null | undefined, chosen: Readonly<Record<string, readonly string[]>>): Record<string, string> {
  return {
    ...valuesOf([...drafts]),
    ...Object.fromEntries(itemsBlocks(view).map((block) => [block.key, (chosen[block.key] ?? []).join(',')])),
  }
}
