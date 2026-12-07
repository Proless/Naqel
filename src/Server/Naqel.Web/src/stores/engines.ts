import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { api, dataOf, type Complete } from '../api/client'
import type { components } from '../api/schema'
import type { NaqelEvent } from '../api/events'

export type EngineInfo = Complete<components['schemas']['EngineInfo']>

/**
 * The engines that run jobs (10d): listed once connected, as the side bar shows a page for each, again when the events
 * say they changed, and their facts kept up to date from the events next to the jobs' progress (ADR-0024).
 */
export const useEngines = defineStore('engines', () => {
  const all = ref<EngineInfo[]>([])
  const loaded = ref(false)

  async function load(): Promise<void> {
    all.value = dataOf(await api.GET('/api/v1/engines'))
    loaded.value = true
  }

  return {
    all,
    loaded,
    load,
    byName: computed(() => new Map(all.value.map((engine) => [engine.name, engine]))),
    titleOf: (name: string) => all.value.find((engine) => engine.name === name)?.title ?? name,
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
