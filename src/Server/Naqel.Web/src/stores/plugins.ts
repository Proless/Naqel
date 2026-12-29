import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { api, dataOf } from '../api/client'
import { currentLocale, t } from '../i18n'
import type { NaqelEvent } from '../api/events'
import { pluginSettingsPath, pluginSlugs } from '../lib/addresses'
import { pagesOf } from '../lib/pages'
import { restartNeeded, withSettingsPages, type PluginEntry, type PluginInfo, type PluginPackage } from '../lib/plugins'
import type { SettingValue } from '../lib/settings'
import type { PluginSource } from '../lib/server-settings'

/**
 * The server's plugins: those installed, listed when they're first needed, as the side bar lists their pages, and again
 * when the events say they changed, or the accounts some of their pages are about,
 * the updates the catalog has for them, and what the catalog found. Installing, updating, removing and turning plugins off and on take effect at once.
 */
export const usePlugins = defineStore('plugins', () => {
  const all = ref<PluginInfo[]>([])
  const loaded = ref(false)
  /** What the last search found, or null before searching. */
  const found = ref<PluginPackage[] | null>(null)
  /** The addresses of the sources the last search couldn't reach. */
  const unreachable = ref<string[]>([])
  let searched = ''
  /** The newer versions the catalog has for those installed, once asked for; none where the sources can't be read. */
  const updates = ref<PluginPackage[]>([])
  let updatesWanted = false
  /** Every source the catalog searches, the one that comes with Naqel first, once asked for. */
  const sources = ref<PluginSource[]>([])

  async function load(): Promise<void> {
    all.value = dataOf(await api.GET('/api/v1/plugins'))
    loaded.value = true
  }

  // Each as its addresses have it
  const slugs = computed(() => pluginSlugs(all.value))

  const path = (pluginId: string) => ({ params: { path: { pluginId } } })

  async function checkUpdates(): Promise<void> {
    updatesWanted = true
    try {
      updates.value = dataOf(await api.GET('/api/v1/plugins/updates'))
    } catch {
      // A source that can't be reached offers no updates; installing says why
      updates.value = []
    }
  }

  async function search(query: string): Promise<void> {
    const answer = dataOf(await api.GET('/api/v1/plugins/catalog', { params: { query: { query } } }))
    searched = query
    found.value = answer.packages
    unreachable.value = answer.unreachableSources
  }

  return {
    all,
    /** Those installed, not those built into Naqel, as the desktop shows them. */
    installed: computed(() => all.value.filter((plugin) => !plugin.builtIn)),
    restartNeeded: computed(() => restartNeeded(all.value)),
    /** Those with a page of their own in Settings, by name. */
    withSettings: computed(() => withSettingsPages(all.value, currentLocale())),
    /** Where a plugin's settings are. */
    settingsPathOf: (pluginId: string) => pluginSettingsPath(slugs.value.get(pluginId) ?? ''),
    /** The plugin an address has, or undefined where none is called that. */
    atAddress: (slug: unknown) => all.value.find((plugin) => slugs.value.get(plugin.id) === slug),
    /** The pages of those loaded, for the side bar, by their plugins' names. */
    pages: computed(() => pagesOf(all.value, currentLocale())),
    loaded,
    found,
    unreachable,
    updates,
    sources,
    async loadSources(): Promise<void> {
      sources.value = dataOf(await api.GET('/api/v1/plugins/sources'))
    },
    /** What the UIs call the source at an address: its name, or the address for one that isn't listed */
    sourceName(address: string): string {
      const source = sources.value.find((each) => each.address === address)
      return source?.builtIn ? t('plugins.sources.bundled') : (source?.name ?? address)
    },
    load,
    /** What a plugin is called, or its id for one that isn't installed any more */
    nameOf: (pluginId: string): string => all.value.find((plugin) => plugin.id === pluginId)?.name ?? pluginId,
    checkUpdates,
    /** The update the catalog has for an installed plugin, or undefined */
    updateFor(pluginId: string): PluginPackage | undefined {
      return updates.value.find((update) => update.id.toLowerCase() === pluginId.toLowerCase())
    },
    take(event: NaqelEvent | null): void {
      // A page about a service's accounts is there only while there's one
      if (loaded.value && (event === null || event.type === 'plugins' || event.type === 'accounts')) {
        void load().catch(() => undefined)
        if (updatesWanted && event?.type !== 'accounts') void checkUpdates()
      }
    },
    search,
    /** Installs a version of a plugin from a source; who it's from is known from then on, which the catalog's answer then says. */
    async install(pluginId: string, version: string, source: string): Promise<void> {
      await api.POST('/api/v1/plugins/{pluginId}/install', { params: { path: { pluginId }, query: { version, source } } })
      if (found.value?.some((each) => each.newPublisher || each.replacesAnother)) await search(searched).catch(() => undefined)
    },
    /** Installs a plugin from its package, or a ZIP file of its folder, and gives it as it is then. */
    async installFile(file: Blob): Promise<PluginInfo> {
      const plugin = dataOf(
        await api.POST('/api/v1/plugins/install', {
          // The file as it is, which the description can only call a stream
          body: file as never,
          bodySerializer: (body) => body as unknown as Blob,
          headers: { 'Content-Type': 'application/octet-stream' },
        }),
      )
      if (found.value) await search(searched).catch(() => undefined)
      return plugin
    },
    async remove(pluginId: string): Promise<void> {
      await api.DELETE('/api/v1/plugins/{pluginId}', path(pluginId))
    },
    /** Turns a plugin on or off; the list follows from the events. */
    async setEnabled(pluginId: string, enabled: boolean): Promise<void> {
      if (enabled) {
        await api.POST('/api/v1/plugins/{pluginId}/enable', path(pluginId))
      } else {
        await api.POST('/api/v1/plugins/{pluginId}/disable', path(pluginId))
      }
    },
    async settings(pluginId: string): Promise<SettingValue[]> {
      return dataOf(await api.GET('/api/v1/plugins/{pluginId}/settings', path(pluginId)))
    },
    /** Changes some of a plugin's settings together, each to a value or to its default with null; the plugin checks them all first. */
    async setSettings(pluginId: string, values: Record<string, string | null>): Promise<void> {
      await api.PUT('/api/v1/plugins/{pluginId}/settings', { ...path(pluginId), body: values })
    },
    /**
     * Runs one of a plugin's actions, such as a test notification, with the values typed, and for an entry's, its kind
     * and the entry, whose kept secrets count; it answers what happened, in Naqel's language.
     */
    async runAction(pluginId: string, action: string, settings: Record<string, string>, entry?: { kind: string; id: string | null }): Promise<string> {
      const body = { settings, entryKind: entry?.kind ?? null, entryId: entry?.id ?? null }
      return dataOf(await api.POST('/api/v1/plugins/{pluginId}/actions/{action}', { params: { path: { pluginId, action } }, body })).message
    },
    /** A plugin's entries, such as its webhooks, of every kind, in the order they were added; secrets only as set. */
    async entries(pluginId: string): Promise<PluginEntry[]> {
      return dataOf(await api.GET('/api/v1/plugins/{pluginId}/entries', path(pluginId)))
    },
    async addEntry(pluginId: string, kind: string, name: string, settings: Record<string, string>): Promise<PluginEntry> {
      return dataOf(await api.POST('/api/v1/plugins/{pluginId}/entries', { ...path(pluginId), body: { kind, name, settings } }))
    },
    /** Changes an entry; a secret left out keeps its value. */
    async updateEntry(pluginId: string, entryId: string, name: string, settings: Record<string, string>): Promise<PluginEntry> {
      return dataOf(await api.PUT('/api/v1/plugins/{pluginId}/entries/{entryId}', { params: { path: { pluginId, entryId } }, body: { name, settings } }))
    },
    async removeEntry(pluginId: string, entryId: string): Promise<void> {
      await api.DELETE('/api/v1/plugins/{pluginId}/entries/{entryId}', { params: { path: { pluginId, entryId } } })
    },
  }
})
