import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { PluginPackage } from '../lib/plugins'
import { usePlugins } from '../stores/plugins'
import { usePluginInstall } from './usePluginInstall'

vi.mock('@nuxt/ui/composables', () => ({ useToast: () => ({ add: vi.fn() }) }))

const found = (newPublisher: boolean, id = 'acme.greeting'): PluginPackage => ({
  id, version: '1.0.0', title: 'Greeting', description: null, authors: null, owners: ['Acme'], verified: false, official: false, newPublisher, replacesAnother: false,
  homePage: null, license: null, licensePage: null, category: null, uses: [], source: 'https://api.nuget.org/v3/index.json', included: false, compatible: true,
})

describe('installing a plugin', () => {
  let installed: string[]

  beforeEach(() => {
    setActivePinia(createPinia())
    installed = []
    const plugins = usePlugins()
    plugins.install = (id: string) => {
      installed.push(id)
      return Promise.resolve()
    }
    plugins.load = () => Promise.resolve()
  })

  it('asks before the first from someone, and installs it only once the user agrees', async () => {
    const { install, asking, answer } = usePluginInstall()

    const refused = install(found(true))
    expect(asking.value?.id).toBe('acme.greeting')
    expect(installed).toEqual([])
    answer(false)
    expect(await refused).toBe(false)
    expect(asking.value).toBeNull()
    expect(installed).toEqual([])

    const agreed = install(found(true))
    answer(true)
    // The dialog closes after its button, which is no second answer
    answer(false)
    expect(await agreed).toBe(true)
    expect(installed).toEqual(['acme.greeting'])
  })

  it("doesn't ask about someone the user has a plugin from", async () => {
    const { install, asking } = usePluginInstall()

    expect(await install(found(false))).toBe(true)
    expect(asking.value).toBeNull()
    expect(installed).toEqual(['acme.greeting'])
  })

  it("asks before someone else's plugin takes the place of one with the same id", async () => {
    const { install, asking, answer } = usePluginInstall()

    const replacing = install({ ...found(false), replacesAnother: true })
    expect(asking.value?.id).toBe('acme.greeting')
    answer(false)

    expect(await replacing).toBe(false)
    expect(installed).toEqual([])
  })

  it('goes on with the one asked about last, as the one before was never agreed to', async () => {
    const { install, answer } = usePluginInstall()

    const first = install(found(true, 'acme.first'))
    const second = install(found(true, 'acme.second'))
    answer(true)

    expect(await first).toBe(false)
    expect(await second).toBe(true)
    expect(installed).toEqual(['acme.second'])
  })
})
