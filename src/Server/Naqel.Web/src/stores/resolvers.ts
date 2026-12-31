import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api, dataOf, type Complete } from '../api/client'
import type { components } from '../api/schema'
import type { NaqelEvent } from '../api/events'
import { translatePlugin } from '../i18n/plugins'

export type ResolverInfo = Complete<components['schemas']['ResolverInfo']>
export type LinkResolvers = Complete<components['schemas']['LinkResolvers']>

/**
 * The resolvers, which say how Naqel gets at what a link leads to: the engines, for the links they take themselves, and those
 * plugins add, such as Real-Debrid, in the order a new transfer is offered to them. Listed once connected, and again when the
 * events say they changed.
 */
export const useResolvers = defineStore('resolvers', () => {
  const all = ref<ResolverInfo[]>([])

  async function load(): Promise<void> {
    all.value = dataOf(await api.GET('/api/v1/resolvers'))
  }

  const named = (name: string) => all.value.find((each) => each.name === name)

  return {
    all,
    load,
    /** A resolver's title, in the UI's language from its plugin's words, or its name for one that's gone */
    titleOf: (name: string): string => {
      const resolver = named(name)
      return resolver ? translatePlugin(resolver.pluginId, `${resolver.engine === name ? 'engines' : 'resolvers'}.${name}.title`, resolver.title) : name
    },
    /** The plugin a resolver comes from, or null for Naqel's own */
    pluginOf: (name: string): string | null => named(name)?.pluginId ?? null,
    /** The service a resolver's links may need an account at */
    serviceOf: (name: string): string | null => named(name)?.service ?? null,
    /** The plugin whose words a resolver's views and settings are in: its engine's */
    wordsOf: (name: string): string | null => named(named(name)?.engine ?? name)?.pluginId ?? null,
    /** Whether it writes anywhere in a file, in any order, where its transfers' location lets it */
    needsRandomAccess: (name: string): boolean => named(name)?.needs === 'RandomAccess',
    /** Whether it can only work in a real folder, and so works in the work folder where its transfers go elsewhere */
    needsLocalFolder: (name: string): boolean => named(name)?.needs === 'LocalFolder',
    transferSettingsOf: (name: string) => named(name)?.transferSettings ?? [],
    /** Which resolvers take each link, in the links' order, and the one it goes to while none is chosen */
    find: async (links: string[], signal?: AbortSignal): Promise<LinkResolvers[]> => dataOf(await api.POST('/api/v1/resolvers/find', { body: { links }, signal })),
    take(event: NaqelEvent | null): void {
      // A plugin's lists can be among what its transfers choose from, such as yt-dlp's presets
      if (event === null || event.type === 'engines' || event.type === 'plugins') {
        void load().catch(() => undefined)
      }
    },
  }
})
