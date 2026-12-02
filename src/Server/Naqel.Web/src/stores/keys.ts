import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api, dataOf, type Complete } from '../api/client'
import type { components } from '../api/schema'

export type ApiKeyInfo = Complete<components['schemas']['ApiKeyInfo']>
export type NewApiKey = Complete<components['schemas']['NewApiKey']>

/**
 * The server's API keys, for apps and scripts: the server's own, not the contracts', so no event says they changed;
 * they're listed again after each change made here.
 */
export const useKeys = defineStore('keys', () => {
  const all = ref<ApiKeyInfo[]>([])
  const loaded = ref(false)

  async function load(): Promise<void> {
    all.value = dataOf(await api.GET('/api/v1/auth/keys'))
    loaded.value = true
  }

  return {
    all,
    loaded,
    load,
    /** Makes a key; the key itself is in this answer only. */
    async create(name: string): Promise<NewApiKey> {
      const key = dataOf(await api.POST('/api/v1/auth/keys', { body: { name } }))
      await load()
      return key
    },
    async remove(id: string): Promise<void> {
      await api.DELETE('/api/v1/auth/keys/{id}', { params: { path: { id } } })
      await load()
    },
  }
})
