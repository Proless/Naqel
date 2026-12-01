import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api, dataOf, type Complete } from '../api/client'
import type { components } from '../api/schema'

export type LocationInfo = Complete<components['schemas']['LocationInfo']>

/** The server's storage locations, where downloads can go; listed when they're needed. */
export const useLocations = defineStore('locations', () => {
  const all = ref<LocationInfo[]>([])
  return {
    all,
    async load(): Promise<void> {
      all.value = dataOf(await api.GET('/api/v1/locations'))
    },
  }
})
