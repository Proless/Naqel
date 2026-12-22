import type { Complete } from '../api/client'
import type { components } from '../api/schema'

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

/** The kinds of block this UI draws in a link's view; a page's has buttons too (`pageBlocks`). */
export const knownBlocks = ['text', 'notice', 'facts', 'fields', 'items', 'table', 'group'] as const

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
