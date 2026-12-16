import type { Complete } from '../api/client'
import { t } from '../i18n'
import type { components } from '../api/schema'

export type PluginInfo = Complete<components['schemas']['PluginInfo']>
export type EntryKind = Complete<components['schemas']['EntryKind']>
export type PluginEntry = Complete<components['schemas']['PluginEntryInfo']>
export type PluginPackage = Complete<components['schemas']['PluginPackage']>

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
  return null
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
 * installed or coming isn't offered again, another version of one installed is an update, and a package not built
 * for this Naqel can't be installed.
 */
export function packageAction(found: PluginPackage, installed: readonly PluginInfo[]): { label: string; enabled: boolean } {
  const plugin = installed.find((each) => each.id.toLowerCase() === found.id.toLowerCase())
  const current = plugin !== undefined && (plugin.version === found.version || plugin.pendingVersion === found.version)
  return { label: t(current ? 'plugins.actions.installed' : plugin ? 'plugins.actions.update' : 'plugins.actions.install'), enabled: found.compatible && !current }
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
 * What a plugin's entry shows under its name: its first setting's value, such as a webhook's URL, unless that's a
 * secret or empty.
 */
export function entrySummary(kind: EntryKind, entry: PluginEntry): string | null {
  const first = kind.settings[0]
  return first && first.kind !== 'Secret' ? entry.settings[first.key] || null : null
}
