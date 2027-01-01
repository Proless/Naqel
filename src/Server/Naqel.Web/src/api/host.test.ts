import { afterEach, describe, expect, it } from 'vitest'
import { connectHost, host, hostAvailable } from './host'

// The app, as the page sees it: it takes messages through invokeCSharpAction, and answers through window.naqelHost
function fakeApp(answer: (message: { id?: number; call: string; [key: string]: unknown }) => { result?: unknown; error?: string } | undefined) {
  const messages: { id?: number; call: string; [key: string]: unknown }[] = []
  window.invokeCSharpAction = (message) => {
    const received = message as { id?: number; call: string }
    messages.push(received)
    const reply = answer(received)
    if (received.id !== undefined && reply) {
      setTimeout(() => window.naqelHost?.answer(received.id!, reply.result ?? null, reply.error ?? null))
    }
  }
  return messages
}

describe('the desktop app the page runs in', () => {
  afterEach(() => {
    delete window.invokeCSharpAction
    delete window.naqelHost
  })

  it('is there only when the web view gives the page a way to reach it', async () => {
    expect(hostAvailable()).toBe(false)
    expect(await connectHost(100)).toBe(false)
    await expect(host.pickFolder('Save to')).rejects.toThrow('Only available in the desktop app')
  })

  it('is told the page is ready, once the web view lets the page reach it', async () => {
    const connecting = connectHost(1000)
    const messages = fakeApp(() => undefined)
    expect(await connecting).toBe(true)
    expect(messages).toEqual([{ call: 'ready' }])
  })

  it('answers each call by its id, also when the answers come in another order', async () => {
    const answers: (() => void)[] = []
    const messages: { id?: number; call: string; title?: string }[] = []
    window.invokeCSharpAction = (message) => {
      const received = message as { id: number; call: string; title?: string }
      messages.push(received)
      answers.push(() =>
        window.naqelHost?.answer(received.id, received.call === 'pickFolder' ? { path: `/home/${received.title}`, uri: `file:///home/${received.title}/` } : null, null),
      )
    }
    await connectHost()
    const first = host.pickFolder('first')
    const second = host.pickFolder('second')
    answers[2]!()
    answers[1]!()
    expect(await second).toEqual({ path: '/home/second', uri: 'file:///home/second/' })
    expect(await first).toEqual({ path: '/home/first', uri: 'file:///home/first/' })
    expect(new Set(messages.slice(1).map((message) => message.id)).size).toBe(2)
  })

  it('turns what the app refused into an error', async () => {
    fakeApp((message) => (message.call === 'setDesktopOption' ? { error: 'Access to the registry key is denied.' } : { result: {} }))
    await connectHost()
    await expect(host.setOption('startsWithSystem', true)).rejects.toThrow('Access to the registry key is denied.')
  })

  it("answers a server's page too, which never says it's ready", async () => {
    const messages = fakeApp((message) => ({ result: message.call === 'saveToDevice' ? { errors: [null], showsTransfers: true } : null }))
    const items = [{ path: 'films/a.mkv', isFolder: false }]
    expect(await host.saveToDevice('media', items)).toEqual({ errors: [null], showsTransfers: true })
    await host.showTransfers()
    expect(messages).toMatchObject([{ call: 'saveToDevice', location: 'media', items }, { call: 'showTransfers' }])
  })

  it('hears the links the app hands over', async () => {
    fakeApp(() => undefined)
    await connectHost()
    const heard: string[][] = []
    const stop = host.onLinks((links) => heard.push(links))
    window.naqelHost!.links(['https://example.test/a.iso', 'magnet:?xt=urn:btih:abc'])
    stop()
    window.naqelHost!.links(['https://example.test/b.iso'])
    expect(heard).toEqual([['https://example.test/a.iso', 'magnet:?xt=urn:btih:abc']])
  })
})
