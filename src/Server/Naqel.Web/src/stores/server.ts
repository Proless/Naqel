import { defineStore } from 'pinia'
import { t } from '../i18n'
import { computed, ref } from 'vue'
import { api, dataOf, onUnauthorized, type AccessInfo, type NaqelInfo } from '../api/client'
import { followEvents, type EventsStatus } from '../api/events'
import { useDeviceFiles } from './device-files'
import { useTransfers } from './transfers'
import { useEnded } from './ended'
import { useSpeeds } from './speeds'
import { useLocations } from './locations'
import { usePlugins } from './plugins'
import { useAccounts } from './accounts'
import { useEngines } from './engines'
import { useResolvers } from './resolvers'
import { usePluginMessages } from './pluginMessages'
import { useSettings } from './settings'
import { usePrompts } from './prompts'
import type { Router } from 'vue-router'

/**
 * The server as the whole UI sees it: who may use it, which Naqel it is, where transfers go by default, and whether
 * its events come through. It follows the events for the stores of what they're about.
 */
export const useServer = defineStore('server', () => {
  const access = ref<AccessInfo | null>(null)
  const info = ref<NaqelInfo | null>(null)
  const status = ref<EventsStatus>('connecting')
  const settings = useSettings()
  const ended = useEnded()
  const defaultDestination = computed(() => settings.current?.defaultDestination ?? null)
  let router: Router | undefined
  let stopFollowing: (() => void) | undefined

  async function refreshAccess(): Promise<void> {
    access.value = dataOf(await api.GET('/api/v1/auth'))
    settings.takeUi(access.value.ui)
  }

  function follow(): void {
    const store = useTransfers()
    const prompts = usePrompts()
    const speeds = useSpeeds()
    // The other sections list what they show when they're first opened, and again when it changes
    const sections = [useLocations(), usePlugins(), useAccounts(), useEngines(), useResolvers(), usePluginMessages()]
    stopFollowing?.()
    stopFollowing = followEvents({
      onEvent(event) {
        prompts.take(event)
        sections.forEach((section) => section.take(event))
        store.take(event)
        speeds.take(event)
        ended.take(event)
        settings.take(event)
      },
      load: async () => {
        const [transfers, waiting] = await Promise.all([api.GET('/api/v1/transfers'), api.GET('/api/v1/prompts'), settings.load()])
        const listed = dataOf(transfers)
        store.reset(listed)
        ended.reset(listed)
        prompts.reset(dataOf(waiting))
        speeds.take(null)
        // What the other sections show may have changed while the connection was lost
        sections.forEach((section) => section.take(null))
      },
      onStatus: (value) => (status.value = value),
      onUnauthorized: () => void signedOut(),
    })
  }

  async function signedOut(): Promise<void> {
    stopFollowing?.()
    stopFollowing = undefined
    ended.heard()
    await refreshAccess().catch(() => undefined)
    const current = router?.currentRoute.value
    if (router && current && current.name !== 'sign-in') {
      await router.push({ name: 'sign-in', query: { next: current.fullPath } })
    }
  }

  // A request turned away, such as after the password changed elsewhere, ends this sign-in
  onUnauthorized(() => void signedOut())

  return {
    access,
    info,
    status,
    defaultDestination,
    async start(app: Router) {
      router = app
      await refreshAccess()
      info.value = dataOf(await api.GET('/api/info'))
      if (access.value?.allowed) {
        follow()
      }
    },
    async signIn(password: string) {
      await api.POST('/api/v1/auth/sign-in', { body: { password } })
      await refreshAccess()
      follow()
    },
    async signOut() {
      await useDeviceFiles().stop()
      await api.POST('/api/v1/auth/sign-out')
      await signedOut()
    },
    /** Gives the server a password, or a new one, or with null none; this browser stays signed in with a new one. */
    async setPassword(password: string | null, currentPassword: string | null = null) {
      await api.PUT('/api/v1/auth/password', { body: { password, currentPassword } })
      await refreshAccess()
    },
  }
})
