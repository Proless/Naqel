import type { Complete } from '../api/client'
import type { components } from '../api/schema'
import { translatePlugin } from '../i18n/plugins'
import { pluginPagePath, pluginSlugs } from './addresses'
import type { PluginInfo } from './plugins'

export type PluginPage = Complete<components['schemas']['PluginPage']>
export type PageIcon = components['schemas']['PageIcon']
export type PageResponse = Complete<components['schemas']['PageResponse']>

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
  /** Its plugin as its address has it */
  plugin: string
  key: string
  title: string
  description: string | null
  icon: string
  live: boolean
  to: string
}

/** The key under which a page's fields and buttons are worded: `pages.<page>`. */
export function pagePrefix(key: string): string {
  return `pages.${key}`
}

/** The pages of the plugins loaded, by their plugins' names in the UI's language, each plugin's in the order it added them. */
export function pagesOf(plugins: readonly PluginInfo[], locale: string): PageEntry[] {
  const slugs = pluginSlugs(plugins)
  return plugins
    .filter((plugin) => plugin.status === 'Loaded' && plugin.pages.length > 0)
    .sort((one, other) => one.name.localeCompare(other.name, locale))
    .flatMap((plugin) =>
      plugin.pages.map((page) => ({
        pluginId: plugin.id,
        plugin: slugs.get(plugin.id)!,
        key: page.key,
        title: translatePlugin(plugin.id, `pages.${page.key}.title`, page.title),
        description: page.description == null ? null : translatePlugin(plugin.id, `pages.${page.key}.description`, page.description),
        icon: pageIcons[page.icon] ?? pageIcons.Page,
        live: page.live,
        to: pluginPagePath(slugs.get(plugin.id)!, page.key),
      })),
    )
}
