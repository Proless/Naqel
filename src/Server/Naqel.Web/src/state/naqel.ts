import { inject, ref, type InjectionKey, type Ref } from 'vue'
import type { Router } from 'vue-router'
import { api, dataOf, onUnauthorized, type AccessInfo, type NaqelInfo } from '../api/client'
import { followEvents, type EventsStatus } from '../api/events'
import { createJobs, type Jobs } from './jobs'

/** The server as the whole UI sees it: who may use it, which Naqel it is, its jobs, and whether its events come. */
export interface Naqel {
  access: Ref<AccessInfo | null>
  info: Ref<NaqelInfo | null>
  status: Ref<EventsStatus>
  jobs: Jobs
  start(): Promise<void>
  signIn(password: string): Promise<void>
  signOut(): Promise<void>
}

export const naqelKey: InjectionKey<Naqel> = Symbol('naqel')

export function useNaqel(): Naqel {
  const naqel = inject(naqelKey)
  if (!naqel) {
    throw new Error('The app provides Naqel')
  }
  return naqel
}

export function createNaqel(router: Router): Naqel {
  const access = ref<AccessInfo | null>(null)
  const info = ref<NaqelInfo | null>(null)
  const status = ref<EventsStatus>('connecting')
  const jobs = createJobs()
  let stopFollowing: (() => void) | undefined

  async function refreshAccess(): Promise<void> {
    access.value = dataOf(await api.GET('/api/v1/auth'))
  }

  function follow(): void {
    stopFollowing?.()
    stopFollowing = followEvents({
      onEvent: (event) => jobs.apply(event),
      load: async () => jobs.reset(dataOf(await api.GET('/api/v1/jobs'))),
      onStatus: (value) => (status.value = value),
      onUnauthorized: () => void signedOut(),
    })
  }

  async function signedOut(): Promise<void> {
    stopFollowing?.()
    stopFollowing = undefined
    await refreshAccess().catch(() => undefined)
    if (router.currentRoute.value.name !== 'sign-in') {
      await router.push({ name: 'sign-in', query: { next: router.currentRoute.value.fullPath } })
    }
  }

  // A request turned away, such as after the password changed elsewhere, ends this sign-in
  onUnauthorized(() => void signedOut())

  return {
    access,
    info,
    status,
    jobs,
    async start() {
      await refreshAccess()
      info.value = dataOf(await api.GET('/api/info'))
      if (access.value?.allowed) {
        follow()
      }
    },
    async signIn(password) {
      await api.POST('/api/v1/auth/sign-in', { body: { password } })
      await refreshAccess()
      follow()
    },
    async signOut() {
      await api.POST('/api/v1/auth/sign-out')
      await signedOut()
    },
  }
}
