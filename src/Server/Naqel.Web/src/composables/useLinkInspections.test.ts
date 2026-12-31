import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { effectScope, nextTick, reactive, ref } from 'vue'
import { useResolvers, type ResolverInfo } from '../stores/resolvers'
import { useLinkInspections } from './useLinkInspections'

const { post } = vi.hoisted(() => ({ post: vi.fn() }))
vi.mock('../api/client', async (original) => ({ ...(await original<object>()), api: { POST: post } }))

const resolver = (name: string, more: Partial<ResolverInfo> = {}) => ({ name, title: name, engine: name, pluginId: null, acceptsAnyLink: false, transferSettings: [], ...more }) as unknown as ResolverInfo
const page = 'https://video.example.com/watch?v=one'

describe('a link to a web page in New', () => {
  const automatic = reactive(new Map<string, string>())

  beforeEach(() => {
    setActivePinia(createPinia())
    automatic.clear()
    automatic.set(page, 'naqel')
    post.mockReset().mockImplementation(() => Promise.resolve({ data: { resolver: automatic.get(page), view: null } }))
  })

  it('needs a plugin until one is installed, whose resolver then looks at it', async () => {
    const resolvers = useResolvers()
    resolvers.all = [resolver('naqel')]
    const links = effectScope().run(() =>
      useLinkInspections(ref([page]), ref<string | undefined>(), { takersOf: (link) => [automatic.get(link)!], automaticOf: (link) => automatic.get(link) ?? null }, () => undefined),
    )!
    await vi.waitFor(() => expect(links.stateOf(page)?.looking).toBe(false))
    expect([links.isPage(links.stateOf(page)!), links.offerOf(links.stateOf(page)!)]).toEqual([true, null])

    // As the resolvers are found anew: none is known for a moment, then the plugin's
    resolvers.all = [resolver('ytdlp', { pluginId: 'Naqel.Plugin.YtDlp', acceptsAnyLink: true }), resolver('naqel')]
    expect(links.offerOf(links.stateOf(page)!)).toBe('ytdlp')
    automatic.delete(page)
    await nextTick()
    automatic.set(page, 'ytdlp')
    await vi.waitFor(() => expect(links.stateOf(page)?.resolver).toBe('ytdlp'))
    expect(links.isPage(links.stateOf(page)!)).toBe(false)
    expect(post).toHaveBeenCalledTimes(2)
  })
})
