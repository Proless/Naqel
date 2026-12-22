import type { Complete } from '../api/client'
import type { components } from '../api/schema'
import { translatePlugin, translateSetting } from '../i18n/plugins'
import type { PluginInfo } from './plugins'
import { draftOf, isChanged, settingError, valuesOf, type SettingDefinition, type SettingDraft } from './settings'
import { blocksOf, itemsBlocks, knownBlocks, type PluginView, type ViewAction, type ViewBlock } from './views'

export type PluginPage = Complete<components['schemas']['PluginPage']>
export type PageIcon = components['schemas']['PageIcon']
export type PageAnswer = Complete<components['schemas']['PageAnswer']>

/** The kinds a page's view draws: all a link's view does, and buttons. */
export const pageBlocks = [...knownBlocks, 'actions'] as const

/** Each icon a page may have, as one of those the UI bundles. */
export const pageIcons: Record<PageIcon, string> = {
  Page: 'i-lucide-file-text',
  Search: 'i-lucide-search',
  Video: 'i-lucide-clapperboard',
  Music: 'i-lucide-music',
  Feed: 'i-lucide-rss',
  List: 'i-lucide-list',
  Download: 'i-lucide-download',
  Star: 'i-lucide-star',
  Globe: 'i-lucide-globe',
  Calendar: 'i-lucide-calendar',
}

/** A plugin's page as the side bar lists it, in its plugin's words. */
export interface PageEntry {
  pluginId: string
  key: string
  title: string
  description: string | null
  icon: string
  live: boolean
  to: string
}

/** Where a plugin's page is: /pages/<plugin>/<page>. */
export function pagePath(pluginId: string, key: string): string {
  return `/pages/${encodeURIComponent(pluginId)}/${encodeURIComponent(key)}`
}

/** The pages of the plugins loaded, by their plugins' names in the UI's language, each plugin's in the order it added them. */
export function pagesOf(plugins: readonly PluginInfo[], locale: string): PageEntry[] {
  return plugins
    .filter((plugin) => plugin.status === 'Loaded' && plugin.pages.length > 0)
    .sort((one, other) => one.name.localeCompare(other.name, locale))
    .flatMap((plugin) =>
      plugin.pages.map((page) => ({
        pluginId: plugin.id,
        key: page.key,
        title: translatePlugin(plugin.id, `pages.${page.key}.title`, page.title),
        description: page.description == null ? null : translatePlugin(plugin.id, `pages.${page.key}.description`, page.description),
        icon: pageIcons[page.icon] ?? pageIcons.Page,
        live: page.live,
        to: pagePath(plugin.id, page.key),
      })),
    )
}

/** A button's title in its plugin's words: its page's `pages.<page>.actions.<key>.title`. */
export function actionTitle(pluginId: string | null, page: string, action: ViewAction): string {
  return translatePlugin(pluginId, `pages.${page}.actions.${action.key}.title`, action.title)
}

/** How a button looks, by its kind. */
export const actionLooks = { Primary: 'primary', Secondary: 'secondary', Danger: 'danger' } as const

/** The button that Enter in a field presses: the first primary one of the view's, in groups too, or none. */
export function defaultAction(view: PluginView | null | undefined): ViewAction | undefined {
  const every = (blocks: readonly ViewBlock[]): ViewAction[] =>
    blocks.flatMap((block) => (block.type === 'actions' ? block.actions : block.type === 'group' ? every(block.blocks) : []))
  return every(blocksOf(view, pageBlocks)).find((action) => action.kind === 'Primary')
}

/**
 * The fields of a page's view, in its plugin's words (`pages.<page>.fields.<key>`), each from its default, or what was
 * typed in it before where it's still there and that can be.
 */
export function pageDrafts(definitions: readonly SettingDefinition[], pluginId: string | null, page: string, before: readonly SettingDraft[] = []): SettingDraft[] {
  return definitions.map((definition) => {
    const draft = draftOf(translateSetting(definition, pluginId, `pages.${page}.fields`))
    const typed = before.find((each) => each.definition.key === definition.key)
    const kept = typed && isChanged(typed) ? { ...draft, value: typed.value } : draft
    return settingError(kept) && !settingError(draft) ? draft : kept
  })
}

/** What's sent with a page's button: what's typed in the fields that show, and what's chosen of each block of items, by key. */
export function pageValues(drafts: readonly SettingDraft[], view: PluginView | null | undefined, chosen: Readonly<Record<string, readonly string[]>>): Record<string, string> {
  return {
    ...valuesOf([...drafts]),
    ...Object.fromEntries(itemsBlocks(view).map((block) => [block.key, (chosen[block.key] ?? []).join(',')])),
  }
}
