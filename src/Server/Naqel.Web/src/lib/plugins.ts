import type { Complete } from '../api/client'
import { joinParts, t } from '../i18n'
import type { components } from '../api/schema'

export type PluginInfo = Complete<components['schemas']['PluginInfo']>
export type EntryKind = Complete<components['schemas']['EntryKind']>
export type PluginEntry = Complete<components['schemas']['PluginEntryInfo']>
export type PluginPackage = Complete<components['schemas']['PluginPackage']>
export type SettingGroup = Complete<components['schemas']['SettingGroup']>
export type PluginAction = Complete<components['schemas']['PluginAction']>

/** The categories a plugin can say it's in, in the order they show; any other, or none, is uncategorized, shown last. */
export const pluginCategories = ['protocol', 'media', 'file-host', 'storage', 'search', 'automation', 'notification', 'integration'] as const

/** Each category's icon, which its plugins have. */
const categoryIcons: Record<(typeof pluginCategories)[number] | 'none', string> = {
  protocol: 'i-lucide-globe',
  media: 'i-lucide-film',
  'file-host': 'i-lucide-cloud-download',
  storage: 'i-lucide-server',
  search: 'i-lucide-search',
  automation: 'i-lucide-workflow',
  notification: 'i-lucide-bell',
  integration: 'i-lucide-plug',
  none: 'i-lucide-puzzle',
}

/** Plugins of one category, installed or in the catalog. */
export interface PluginGroup<T> {
  category: string
  title: string
  icon: string
  plugins: T[]
}

/** Plugins by their categories, those without any left out, each category's in the order they came. */
export function byCategory<T extends { category: string | null }>(plugins: readonly T[]): PluginGroup<T>[] {
  const known = (category: string | null) => pluginCategories.some((each) => each === category)
  return [
    ...pluginCategories.map((category) => ({ category, title: t(`plugins.categories.${category}`), icon: categoryIcons[category], plugins: plugins.filter((plugin) => plugin.category === category) })),
    { category: 'none', title: t('plugins.categories.none'), icon: categoryIcons.none, plugins: plugins.filter((plugin) => !known(plugin.category)) },
  ].filter((group) => group.plugins.length > 0)
}

/**
 * What to offer at the first start: Naqel's own plugins, and those in folders of packages someone gave this Naqel, that it can
 * use and doesn't have yet. What strangers publish is only in the catalog, where the user looks for it.
 */
export function pluginsToOffer(found: readonly PluginPackage[], installed: readonly PluginInfo[]): PluginPackage[] {
  return found.filter((each) => (each.official || !/^https?:/i.test(each.source)) && packageAction(each, installed).enabled)
}

/** What the user should know a plugin can use of theirs, such as their website accounts, each as a line. */
export function usesOf(plugin: { uses: readonly string[] }): string[] {
  return plugin.uses.includes('website-accounts') ? [t('plugins.uses.websiteAccounts')] : []
}

/** A section of a plugin's settings page: a group's settings and the actions shown with them, or null's, those in none. */
export interface SettingsSection<T> {
  group: SettingGroup | null
  drafts: T[]
  actions: PluginAction[]
}

/**
 * A plugin's settings page, in sections: first the settings in no group, or in one it didn't add, with the actions on
 * its settings in none, then each group's, in the order it added them, those with nothing in them left out.
 */
export function settingsSections<T extends { definition: { group?: string | null } }>(plugin: PluginInfo, drafts: readonly T[]): SettingsSection<T>[] {
  const known = (group: string | null | undefined) => plugin.settingGroups.some((each) => each.key === group)
  const own = plugin.actions.filter((action) => !action.entryKind)
  const groups = plugin.settingGroups.map((group) => ({
    group,
    drafts: drafts.filter((draft) => draft.definition.group === group.key),
    actions: own.filter((action) => action.group === group.key),
  }))
  return [
    { group: null, drafts: drafts.filter((draft) => !known(draft.definition.group)), actions: own.filter((action) => !known(action.group)) },
    ...groups.filter((section) => section.drafts.length > 0 || section.actions.length > 0),
  ]
}

/** The actions on a kind of entry's entries, such as a webhook's test. */
export function entryActions(plugin: PluginInfo | undefined, kind: string): PluginAction[] {
  return plugin?.actions.filter((action) => action.entryKind === kind) ?? []
}

/**
 * Whether something waits for the server to start again: a plugin to install, update or remove whose files were still
 * in use, such as a native library. Everything else changes at once.
 */
export function restartNeeded(plugins: readonly PluginInfo[]): boolean {
  return plugins.some((plugin) => plugin.status === 'Pending' || plugin.pendingRemoval || plugin.pendingVersion !== null)
}

/** What a plugin's badge says, if anything: what waits for a restart, that it's turned off, or that it didn't load. */
export function pluginBadge(plugin: PluginInfo): { label: string; color: 'warning' | 'error' | 'info' | 'neutral' } | null {
  if (plugin.pendingRemoval) return { label: t('plugins.badges.removedOnRestart'), color: 'warning' }
  if (plugin.pendingVersion !== null && plugin.status !== 'Pending') return { label: t('plugins.badges.updatesOnRestart', { version: plugin.pendingVersion }), color: 'info' }
  if (plugin.status === 'Pending') return { label: t('plugins.badges.installsOnRestart'), color: 'info' }
  if (plugin.status === 'Disabled') return { label: t('plugins.badges.turnedOff'), color: 'neutral' }
  if (plugin.status === 'Failed') return { label: t('plugins.badges.didntLoad'), color: 'error' }
  if (plugin.unresponsive) return { label: t('plugins.badges.notResponding'), color: 'warning' }
  return null
}

/** A plugin's version and who made it, as a line; empty for one that says neither, as it hasn't loaded. */
export function versionOf(plugin: PluginInfo): string {
  return joinParts(plugin.version, plugin.authors && t('plugins.by', { authors: plugin.authors }))
}

/** Whether a plugin can be turned off and on: one installed that's loaded, turned off, or failed to load. */
export function canSwitch(plugin: PluginInfo): boolean {
  return !plugin.builtIn && (plugin.status === 'Loaded' || plugin.status === 'Disabled' || plugin.status === 'Failed')
}

/**
 * The plugins with a page of their own in Settings: those loaded with settings or lists of their own, by name in the
 * UI's language.
 */
export function withSettingsPages(plugins: readonly PluginInfo[], locale: string): PluginInfo[] {
  return plugins.filter((plugin) => plugin.status === 'Loaded' && plugin.hasSettings).sort((one, other) => one.name.localeCompare(other.name, locale))
}

/**
 * What can be done with a package the catalog found, against what's installed, as the desktop offers it: the version
 * installed or coming isn't offered again, another version of one installed is an update, unless it's someone else's plugin
 * that would take its place, and a package not built
 * for this Naqel can't be installed.
 */
export function packageAction(found: PluginPackage, installed: readonly PluginInfo[]): { label: string; enabled: boolean } {
  const plugin = installed.find((each) => each.id.toLowerCase() === found.id.toLowerCase())
  const current = plugin !== undefined && !found.replacesAnother && (plugin.version === found.version || plugin.pendingVersion === found.version)
  return { label: t(current ? 'plugins.actions.installed' : plugin && !found.replacesAnother ? 'plugins.actions.update' : 'plugins.actions.install'), enabled: found.compatible && !current }
}

/**
 * What to search the catalog for when nothing handles a link: its scheme, without the secure variant's "s", as a
 * plugin is named for the protocol (https: → http, ftps: → ftp, webdavs: → webdav); null for something that isn't a link.
 */
export function catalogQueryFor(link: string): string | null {
  const scheme = /^([a-z][a-z0-9+.-]*):/i.exec(link.trim())?.[1]?.toLowerCase()
  if (!scheme) return null
  return scheme.length > 3 && scheme.endsWith('s') ? scheme.slice(0, -1) : scheme
}

/**
 * What a plugin's entry shows under its name: its first setting's value, such as a webhook's URL, or a choice by its
 * title, unless that's a secret or empty.
 */
export function entrySummary(kind: EntryKind, entry: PluginEntry): string | null {
  const first = kind.settings[0]
  const value = first && first.kind !== 'Secret' ? entry.settings[first.key] || null : null
  return value && (first!.choiceTitles?.[value] ?? value)
}
