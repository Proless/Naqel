import { createPinia, setActivePinia } from 'pinia'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { effectScope, nextTick, ref, type EffectScope } from 'vue'
import type { TransferInfo } from '../api/client'
import { useEnded } from '../stores/ended'
import { useEndedNotices } from './useEndedNotices'
import { useOpenDialog } from './useOpenDialogs'

type Notice = { id: string; title: string; description?: string; duration: number; actions: { onClick: () => void }[]; 'onUpdate:open': (open: boolean) => void }
// The notices on screen, as Nuxt UI's toasts keep them, and where the page went
const screen = vi.hoisted(() => ({ notices: new Map<string, Notice>(), went: [] as string[] }))
vi.mock('@nuxt/ui/composables', () => ({
  useToast: () => ({
    add: (notice: Notice) => screen.notices.set(notice.id, { ...screen.notices.get(notice.id), ...notice }),
    update: (id: string, notice: Partial<Notice>) => screen.notices.has(id) && screen.notices.set(id, { ...screen.notices.get(id)!, ...notice }),
    remove: (id: string) => screen.notices.delete(id),
  }),
}))
vi.mock('vue-router', () => ({ useRouter: () => ({ push: (to: string) => screen.went.push(to) }) }))

const titles = () => [...screen.notices.values()].map(({ title }) => title)
const only = () => [...screen.notices.values()][0]!

describe('the notices of transfers that end', () => {
  let scope: EffectScope
  const dialog = ref(false)

  function end(kind: 'Failed' | 'Completed', name: string, message = 'Not found'): void {
    const transfer = { id: name, reference: `https://example.test/${name}`, state: kind, engine: 'naqel', progress: { files: [] }, error: kind === 'Failed' ? { key: null, message, arguments: {} } : null }
    useEnded().take({ type: 'transfer', time: '', kind, transfer: transfer as unknown as TransferInfo })
  }

  /** Closes a notice as its × does. */
  function close(notice: Notice): void {
    notice['onUpdate:open'](false)
    screen.notices.delete(notice.id)
  }

  beforeEach(() => {
    scope?.stop()
    screen.notices.clear()
    screen.went.length = 0
    dialog.value = false
    setActivePinia(createPinia())
    scope = effectScope()
    scope.run(() => {
      useOpenDialog(() => dialog.value)
      useEndedNotices()
    })
  })

  it('names the one that failed and why, and counts them where there are several', async () => {
    end('Failed', 'a.iso')
    await nextTick()
    expect(only()).toMatchObject({ title: 'a.iso failed', description: 'Not found', duration: Infinity })

    end('Failed', 'b.iso')
    end('Failed', 'c.iso')
    end('Completed', 'd.iso')
    await nextTick()
    expect(titles()).toEqual(['3 transfers failed', 'd.iso completed'])
    expect(only().description).toBe('Not found')

    end('Failed', 'e.iso', 'Refused')
    await nextTick()
    expect(only()).toMatchObject({ title: '4 transfers failed', description: undefined })

    only().actions[0]!.onClick()
    expect(screen.went).toEqual(['/transfers?group=attention'])
  })

  it('starts counting anew once one was dismissed, and goes with the last that no longer is failed', async () => {
    end('Failed', 'a.iso')
    end('Failed', 'b.iso')
    await nextTick()
    close(only())
    end('Failed', 'c.iso')
    await nextTick()
    expect(titles()).toEqual(['c.iso failed'])

    useEnded().take({ type: 'transfer', time: '', kind: 'Removed', transfer: { id: 'c.iso', state: 'Failed' } as TransferInfo })
    await nextTick()
    expect(titles()).toEqual([])
  })

  it('gives the completed ones their time anew with each that completes', async () => {
    end('Completed', 'a.iso')
    await nextTick()
    const before = only().duration
    end('Completed', 'b.iso')
    await nextTick()

    expect(titles()).toEqual(['2 transfers completed'])
    expect(only().duration).not.toBe(before)
  })

  it('waits while a dialog is open, over whose buttons it would lie', async () => {
    end('Failed', 'a.iso')
    end('Completed', 'b.iso')
    await nextTick()
    const { id } = only()
    dialog.value = true
    await nextTick()
    expect(titles()).toEqual([])

    end('Failed', 'c.iso')
    end('Completed', 'd.iso')
    await nextTick()
    expect(titles()).toEqual([])

    dialog.value = false
    await nextTick()
    // The completed one the user saw before isn't told again; and the notice is another, as the closed one is still going
    expect(titles()).toEqual(['2 transfers failed', 'd.iso completed'])
    expect(only().id).not.toBe(id)
  })
})
