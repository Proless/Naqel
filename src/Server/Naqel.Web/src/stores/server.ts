import { defineStore } from 'pinia'
import { ref } from 'vue'
import { api, dataOf, onUnauthorized, type AccessInfo, type NaqelInfo } from '../api/client'
import { followEvents, type EventsStatus } from '../api/events'
import { useDownloads } from './downloads'
import { useToasts } from '../composables/useToasts'
import { jobName } from '../lib/format'
import type { Router } from 'vue-router'

/**
 * The server as the whole UI sees it: who may use it, which Naqel it is, where downloads go by default, and whether
 * its events come through. It follows the events for the downloads store, and announces jobs that end.
 */
export const useServer = defineStore('server', () => {
  const access = ref<AccessInfo | null>(null)
  const info = ref<NaqelInfo | null>(null)
  const status = ref<EventsStatus>('connecting')
  const defaultDestination = ref<string | null>(null)
  let router: Router | undefined
  let stopFollowing: (() => void) | undefined

  async function refreshAccess(): Promise<void> {
    access.value = dataOf(await api.GET('/api/v1/auth'))
  }

  async function loadSettings(): Promise<void> {
    defaultDestination.value = dataOf(await api.GET('/api/v1/settings')).defaultDestination
  }

  function follow(): void {
    const downloads = useDownloads()
    const toasts = useToasts()
    stopFollowing?.()
    stopFollowing = followEvents({
      onEvent(event) {
        const ended = downloads.take(event)
        if (ended && router) {
          const name = jobName(ended.job)
          const go = router
          toasts.show(
            ended.failed
              ? { tone: 'danger', title: `${name} failed`, description: ended.job.error?.message, action: { label: 'Show', run: () => go.push('/downloads/failed') } }
              : { tone: 'success', title: `${name} finished`, action: { label: 'Show', run: () => go.push('/downloads/completed') } },
          )
        }
        if (event.type === 'settings') {
          defaultDestination.value = event.settings.defaultDestination ?? null
        }
      },
      load: async () => {
        const [jobs] = await Promise.all([api.GET('/api/v1/jobs'), loadSettings()])
        downloads.reset(dataOf(jobs))
      },
      onStatus: (value) => (status.value = value),
      onUnauthorized: () => void signedOut(),
    })
  }

  async function signedOut(): Promise<void> {
    stopFollowing?.()
    stopFollowing = undefined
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
      await api.POST('/api/v1/auth/sign-out')
      await signedOut()
    },
    /** Gives the server a password, or a new one; this browser stays signed in with it. */
    async setPassword(password: string, currentPassword: string | null = null) {
      await api.PUT('/api/v1/auth/password', { body: { password, currentPassword } })
      await refreshAccess()
    },
  }
})
