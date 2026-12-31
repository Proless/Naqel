import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { effectScope, nextTick, ref } from 'vue'
import { TRANSFER_VIEW_MS, useTransferView } from './useTransferView'

// The server's answers, one for each time it's asked: a view whose title counts them, or a failure
const server = vi.hoisted(() => ({ asked: [] as string[], failing: false }))
const asked = server.asked
vi.mock('../api/client', () => ({
  api: {
    GET: vi.fn(async (_path: string, options: { params: { path: { transferId: string } } }) => {
      asked.push(options.params.path.transferId)
      if (server.failing) throw new Error('It went away')
      return { data: { view: { title: `${options.params.path.transferId} ${asked.length}`, image: '', imageType: null, facts: [], blocks: [], refreshOn: [] } } }
    }),
  },
  dataOf: (result: { data: unknown }) => result.data,
}))

// Asks, then lets the answer arrive
async function settle(): Promise<void> {
  await vi.advanceTimersByTimeAsync(0)
  await nextTick()
}

describe("a running transfer's view", () => {
  let scope = effectScope()
  const transferId = ref<string | null>('t1')
  const open = ref(false)
  let shown: ReturnType<typeof useTransferView>

  beforeEach(() => {
    vi.useFakeTimers()
    asked.length = 0
    server.failing = false
    transferId.value = 't1'
    open.value = false
    scope = effectScope()
    shown = scope.run(() => useTransferView(transferId, open))!
  })

  afterEach(() => {
    scope.stop()
    vi.useRealTimers()
  })

  it('is asked for while its details are open, again every few seconds, and not once they close', async () => {
    await settle()
    expect(asked).toEqual([])

    open.value = true
    await settle()
    expect(shown.view.value?.title).toBe('t1 1')
    await vi.advanceTimersByTimeAsync(TRANSFER_VIEW_MS)
    expect(shown.view.value?.title).toBe('t1 2')

    open.value = false
    await settle()
    await vi.advanceTimersByTimeAsync(TRANSFER_VIEW_MS * 3)
    expect(asked).toEqual(['t1', 't1'])
    expect(shown.view.value).toBeNull()
  })

  it('starts afresh for another transfer, and keeps the last view when asking fails, saying why', async () => {
    open.value = true
    await settle()
    transferId.value = 't2'
    await settle()
    expect(shown.view.value?.title).toBe('t2 2')

    server.failing = true
    await vi.advanceTimersByTimeAsync(TRANSFER_VIEW_MS)
    expect([shown.view.value?.title, shown.error.value]).toEqual(['t2 2', 'It went away'])
    // It goes on asking, and the next answer is taken
    server.failing = false
    await vi.advanceTimersByTimeAsync(TRANSFER_VIEW_MS)
    expect([shown.view.value?.title, shown.error.value]).toEqual(['t2 4', null])
    expect(asked).toEqual(['t1', 't2', 't2', 't2'])
  })
})
