import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api, dataOf, type Complete } from '../api/client'
import type { components } from '../api/schema'
import type { NaqelEvent } from '../api/events'
import { translatePlugin } from '../i18n/plugins'

export type EngineInfo = Complete<components['schemas']['EngineInfo']>

/**
 * The engines that run jobs (10d): listed once connected, for their titles and plugins, again when the events say
 * they changed, and what they say about themselves kept up to date from the events next to the jobs' progress.
 */
export const useEngines = defineStore('engines', () => {
  const all = ref<EngineInfo[]>([])

  async function load(): Promise<void> {
    all.value = dataOf(await api.GET('/api/v1/engines'))
  }

  return {
    all,
    load,
    /** An engine's title, in the UI's language from its plugin's words, or its name for one that's gone */
    titleOf: (name: string) => {
      const engine = all.value.find((each) => each.name === name)
      return engine ? translatePlugin(engine.pluginId, `engines.${engine.name}.title`, engine.title) : name
    },
    /** The engines that take any link they're chosen for, such as Video for a page no site of its list names */
    forAnyLink: () => all.value.filter((engine) => engine.capabilities.anyLink),
    /** Each engine with settings of a transfer's own, such as a video's quality, chosen in New */
    withJobSettings: () => all.value.filter((engine) => engine.jobSettings.length > 0),
    /** The plugin an engine comes from, whose words its jobs' facts and errors are in */
    pluginOf: (name: string) => all.value.find((engine) => engine.name === name)?.pluginId ?? null,
    /** What a plugin's engines say about themselves, such as BitTorrent's port */
    factsOf: (pluginId: string) => all.value.filter((engine) => engine.pluginId === pluginId).flatMap((engine) => engine.facts),
    take(event: NaqelEvent | null): void {
      if (event === null || event.type === 'engines') {
        void load().catch(() => undefined)
      } else if (event.type === 'engine-facts') {
        const facts = new Map(event.engines.map((engine) => [engine.name, engine.facts]))
        all.value = all.value.map((engine) => (facts.has(engine.name) ? { ...engine, facts: facts.get(engine.name)! } : engine))
      }
    },
  }
})
