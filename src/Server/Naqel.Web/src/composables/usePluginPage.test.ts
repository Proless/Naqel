import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { effectScope, nextTick, ref } from 'vue'
import { pluginMessages } from '../i18n/plugins'
import { PAGE_VIEW_MS, usePluginPage } from './usePluginPage'

// The server as a page with a field and a button: each time it's asked, a view whose title counts the requests, or
// for a button what its plugin answers; and the toasts the page shows
const server = vi.hoisted(() => ({
  asked: [] as { page: string; action: string | null; rows: string[]; values: Record<string, string> }[],
  failing: null as string | null,
  answer: null as null | Record<string, unknown>,
  hold: null as null | Promise<void>,
  toasts: [] as { color: string; title: string; description?: string }[],
  copied: vi.fn<(text: string) => Promise<void>>(),
}))
vi.mock('../lib/clipboard', () => ({ copyText: server.copied }))
vi.mock('../api/client', () => {
  class NaqelError extends Error {}
  return {
    NaqelError,
    api: {
      POST: vi.fn(async (_path: string, options: { params: { path: { page: string } }; body: { action: string | null; rows: string[]; values: Record<string, string> } }) => {
        server.asked.push({ page: options.params.path.page, action: options.body.action, rows: options.body.rows, values: options.body.values })
        const count = server.asked.length
        if (server.hold) await server.hold
        if (server.failing) throw new NaqelError(server.failing)
        if (options.body.action && server.answer) return { data: { view: null, links: [], resolver: null, message: null, ...server.answer } }
        return {
          data: {
            view: {
              title: `${options.params.path.page} ${count}`,
              image: '',
              imageType: null,
              facts: [],
              blocks: [
                { type: 'fields', fields: [{ key: 'query', title: 'Search for', kind: 'Text', description: null, default: null, choices: [], choiceTitles: {}, choiceFacts: {}, multiple: false, visibleWhen: null, required: false, multiline: false, group: null }] },
                { type: 'actions', actions: [{ key: 'search', title: 'Search', kind: 'Primary', url: null }] },
              ],
              refreshOn: [],
            },
            links: [],
            resolver: null,
            message: null,
          },
        }
      }),
    },
    dataOf: (result: { data: unknown }) => result.data,
  }
})
vi.mock('@nuxt/ui/composables', () => ({ useToast: () => ({ add: (toast: { color: string; title: string; description?: string }) => server.toasts.push(toast) }) }))

async function settle(): Promise<void> {
  await vi.advanceTimersByTimeAsync(0)
  await nextTick()
}

const search = { key: 'search', title: 'Search', kind: 'Primary' as const, url: null, confirm: null, copies: false }

describe("a plugin's page", () => {
  let scope = effectScope()
  const page = ref('search')
  const live = ref(false)
  let shown: ReturnType<typeof usePluginPage>

  beforeEach(() => {
    vi.useFakeTimers()
    server.asked.length = 0
    server.toasts.length = 0
    server.failing = null
    server.answer = null
    server.hold = null
    page.value = 'search'
    live.value = false
    scope = effectScope()
    shown = scope.run(() => usePluginPage(ref('Naqel.Plugin.Example'), page, live))!
  })

  afterEach(() => {
    scope.stop()
    vi.useRealTimers()
  })

  it('shows itself as it opens, with nothing typed, and only once while it is not live', async () => {
    await settle()
    expect([shown.view.value?.title, shown.loading.value, shown.drafts.value.map((draft) => draft.definition.key)]).toEqual(['search 1', false, ['query']])
    await vi.advanceTimersByTimeAsync(PAGE_VIEW_MS * 3)
    expect(server.asked).toEqual([{ page: 'search', action: null, rows: [], values: {} }])
  })

  it("presses a button with what's typed, and takes the view it answers, keeping what's typed", async () => {
    await settle()
    shown.type(shown.drafts.value[0]!, 'cats')
    await shown.press(search)
    expect(server.asked[1]).toEqual({ page: 'search', action: 'search', rows: [], values: { query: 'cats' } })
    expect([shown.view.value?.title, shown.drafts.value[0]!.value, shown.pressing.value]).toEqual(['search 2', 'cats', null])
  })

  it("words its fields anew when its plugin's translations arrive after it answered, keeping what's typed", async () => {
    await settle()
    shown.type(shown.drafts.value[0]!, 'Katzen')
    pluginMessages.value = { 'Naqel.Plugin.Example': { 'pages.search.fields.query.title': 'Suchen nach' } }
    await nextTick()
    expect([shown.drafts.value[0]!.definition.title, shown.drafts.value[0]!.value]).toEqual(['Suchen nach', 'Katzen'])
    pluginMessages.value = {}
  })

  it("keeps what's shown when a row's button only hands links over, and says what the plugin says", async () => {
    await settle()
    server.answer = { links: ['https://www.youtube.com/watch?v=f0'], resolver: 'ytdlp', message: 'Handed over' }
    await shown.press({ key: 'download', title: 'Download', kind: 'Secondary', url: null, confirm: null, copies: false }, ['https://www.youtube.com/watch?v=f0'])
    expect(server.asked[1]).toMatchObject({ action: 'download', rows: ['https://www.youtube.com/watch?v=f0'] })
    expect([shown.view.value?.title, shown.handed.value]).toEqual(['search 1', { links: ['https://www.youtube.com/watch?v=f0'], resolver: 'ytdlp' }])
    expect(server.toasts).toEqual([{ color: 'success', icon: 'i-lucide-circle-check', title: 'Handed over' }])
  })

  it("copies its rows' texts by itself for a button that does so, and says it did or why not", async () => {
    await settle()
    shown.view.value!.blocks.push({ type: 'table', key: 'found', title: 'Found', columns: [], rows: [{ id: 'f0', cells: [], image: '', imageType: null, copyTexts: { copy: 'https://f0.example/' } }], empty: null, actions: [], selectable: false })
    const copy = { key: 'copy', title: 'Copy link', kind: 'Secondary' as const, url: null, confirm: null, copies: true }
    server.copied.mockResolvedValueOnce()
    await shown.press(copy, ['f0'])
    server.copied.mockRejectedValueOnce(new Error('Not allowed'))
    await shown.press(copy, ['f0'])
    expect([server.copied.mock.calls, server.asked.length]).toEqual([[['https://f0.example/'], ['https://f0.example/']], 1])
    expect(server.toasts).toEqual([
      { color: 'success', icon: 'i-lucide-copy', title: 'Copied to clipboard' },
      { color: 'error', icon: 'i-lucide-circle-x', title: 'Copy link', description: 'Not allowed' },
    ])
  })

  it('presses one button at a time', async () => {
    await settle()
    let release = (): void => undefined
    server.hold = new Promise((resolve) => (release = resolve))
    const first = shown.press(search)
    expect(shown.pressing.value).toEqual({ action: 'search', rows: [] })
    await shown.press(search)
    release()
    await first
    expect(server.asked.filter((each) => each.action === 'search')).toHaveLength(1)
  })

  it("says why a button failed under its title, and why the page couldn't be shown, which it tries again", async () => {
    await settle()
    server.failing = 'Failed: Enter a search term'
    await shown.press(search)
    expect(server.toasts).toEqual([{ color: 'error', icon: 'i-lucide-circle-x', title: 'Search', description: 'Failed: Enter a search term' }])
    expect([shown.view.value?.title, shown.failed.value]).toEqual(['search 1', null])

    // Another page starts afresh, loading until it's answered
    let release = (): void => undefined
    server.hold = new Promise((resolve) => (release = resolve))
    page.value = 'other'
    await nextTick()
    expect([shown.view.value, shown.loading.value]).toEqual([null, true])
    release()
    await settle()
    expect([shown.view.value, shown.failed.value, shown.loading.value]).toEqual([null, 'Failed: Enter a search term', false])
    server.hold = null
    server.failing = null
    await shown.show()
    expect([shown.view.value?.title, shown.failed.value]).toEqual(['other 4', null])
  })

  it("while it's live, asks again every few seconds with what's typed, keeping what's shown when that fails", async () => {
    live.value = true
    await settle()
    shown.type(shown.drafts.value[0]!, 'news')
    await vi.advanceTimersByTimeAsync(PAGE_VIEW_MS)
    expect(server.asked[1]).toEqual({ page: 'search', action: null, rows: [], values: { query: 'news' } })
    expect(shown.view.value?.title).toBe('search 2')

    server.failing = 'It went away'
    await vi.advanceTimersByTimeAsync(PAGE_VIEW_MS)
    expect([shown.view.value?.title, shown.failed.value]).toEqual(['search 2', null])
    server.failing = null
    await vi.advanceTimersByTimeAsync(PAGE_VIEW_MS)
    expect(shown.view.value?.title).toBe('search 4')

    live.value = false
    await settle()
    await vi.advanceTimersByTimeAsync(PAGE_VIEW_MS * 3)
    expect(server.asked).toHaveLength(4)
  })
})
