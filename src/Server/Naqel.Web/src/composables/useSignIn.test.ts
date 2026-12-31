import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { PromptInfo } from '../api/client'
import { useAccounts, type ServiceInfo } from '../stores/accounts'
import { usePrompts } from '../stores/prompts'
import { useSignIn } from './useSignIn'

const told = vi.hoisted(() => [] as string[])
vi.mock('@nuxt/ui/composables', () => ({ useToast: () => ({ add: ({ title }: { title: string }) => told.push(title) }) }))

const prompt = (id: string, pluginId: string, transferId: string | null = null) => ({ id, pluginId, request: { transferId } }) as unknown as PromptInfo

describe('signing in to a service', () => {
  // Signing in as the server does it: it ends when the test says so
  let end: { resolve: (account: { name: string }) => void; reject: (failure: unknown) => void }
  let asked = 0

  beforeEach(() => {
    setActivePinia(createPinia())
    told.length = 0
    asked = 0
    const accounts = useAccounts()
    accounts.loaded = true
    accounts.services = [{ service: 'cloud', title: 'Cloud', pluginId: 'Cloud.Plugin' }] as ServiceInfo[]
    accounts.signIn = () => {
      asked++
      return new Promise((resolve, reject) => (end = { resolve: resolve as typeof end.resolve, reject }))
    }
  })

  it('opens the prompt it waits for again, once that was put aside', async () => {
    const { signingIn, signIn } = useSignIn()
    const prompts = usePrompts()
    const signedIn = signIn('cloud')
    expect([...signingIn.value]).toEqual(['cloud'])
    expect(await signIn('cloud')).toBe(false)

    prompts.reset([prompt('of-a-transfer', 'Cloud.Plugin', 'j-1'), prompt('of-another', 'Other.Plugin'), prompt('q-1', 'Cloud.Plugin')])
    expect([...signingIn.value]).toEqual([])
    expect(prompts.chosen).toBeNull()
    expect(await signIn('cloud')).toBe(false)
    expect(prompts.chosen).toBe('q-1')
    expect(asked).toBe(1)

    // Responded to, it goes on
    prompts.reset([])
    expect([...signingIn.value]).toEqual(['cloud'])
    end.resolve({ name: 'Sam' })
    expect(await signedIn).toBe(true)
    expect([...signingIn.value]).toEqual([])
    expect(told).toEqual(['Signed in to Cloud as Sam'])
  })

  it('goes on while its prompt waits, when a proxy ends its request', async () => {
    const { signIn } = useSignIn()
    const prompts = usePrompts()
    const first = signIn('cloud')
    prompts.reset([prompt('q-1', 'Cloud.Plugin')])
    end.reject(new TypeError('cut off'))
    expect(await first).toBe(false)
    expect(told).toEqual([])

    prompts.reset([])
    const second = signIn('cloud')
    end.reject(new TypeError('cut off'))
    expect(await second).toBe(false)
    expect(told).toEqual(["Couldn't sign in to Cloud"])
  })
})
