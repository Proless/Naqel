import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api, dataOf, type Complete } from '../api/client'
import type { NaqelEvent } from '../api/events'
import type { components } from '../api/schema'
import { translatePlugin } from '../i18n/plugins'

export type AccountInfo = Complete<components['schemas']['AccountInfo']>
export type ServiceInfo = Complete<components['schemas']['ServiceInfo']>

/** The service of the websites, Naqel's own, with an account for each site, by its domain */
export const websites = 'websites'

/**
 * The accounts signed in to, which Naqel and its plugins use, and the services that can be signed in to: listed when they're first
 * needed, then again when the events say they changed.
 */
export const useAccounts = defineStore('accounts', () => {
  const all = ref<AccountInfo[]>([])
  const services = ref<ServiceInfo[]>([])
  const loaded = ref(false)

  async function load(): Promise<void> {
    const [accounts, known] = await Promise.all([api.GET('/api/v1/accounts'), api.GET('/api/v1/accounts/services')])
    all.value = dataOf(accounts)
    services.value = dataOf(known)
    loaded.value = true
  }

  return {
    all,
    services,
    loaded,
    load,
    take(event: NaqelEvent | null): void {
      // A plugin installed or removed brings or takes its services, on the next start
      if (loaded.value && (event === null || event.type === 'accounts' || event.type === 'plugins')) {
        void load().catch(() => undefined)
      }
    },
    /** The plugin a service comes from */
    pluginOf: (service: string) => services.value.find((each) => each.service === service)?.pluginId ?? null,
    titleOf: (service: string) => {
      const found = services.value.find((each) => each.service === service)
      return found ? translatePlugin(found.pluginId, `services.${found.service}.title`, found.title) : service
    },
    /**
     * Signs in to a service. Its plugin prompts for what it needs, such as to open a sign-in page, in prompts, which open
     * by themselves; this ends once the user has responded. It's for a link where one needs the account.
     */
    async signIn(service: string, reference: string | null = null): Promise<AccountInfo> {
      return dataOf(await api.POST('/api/v1/accounts/{service}', { params: { path: { service } }, body: { reference } }))
    },
    async signOut(account: AccountInfo): Promise<void> {
      await api.DELETE('/api/v1/accounts/{service}/{accountId}', { params: { path: { service: account.service, accountId: account.id } } })
    },
  }
})
