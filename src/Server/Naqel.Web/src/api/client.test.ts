import { describe, expect, it } from 'vitest'
import { i18n } from '../i18n'
import { api, errorOf, serverMessage, wasCutOff } from './client'

const problem = (body: object, status = 404) =>
  new Response(JSON.stringify(body), { status, statusText: 'Not Found', headers: { 'content-type': 'application/problem+json' } })

describe('a request that was cut off', () => {
  it("is one the server didn't answer: no connection, or a proxy that gave up on it", async () => {
    expect(wasCutOff(new TypeError('Failed to fetch'))).toBe(true)
    expect(wasCutOff(await errorOf(new Response('<html>', { status: 504, statusText: 'Gateway Time-out' })))).toBe(true)
    expect(wasCutOff(await errorOf(problem({ code: 'Failed', detail: 'Signing in was canceled' }, 500)))).toBe(false)
  })
})

describe('a server that never answers', () => {
  // As a browser fails without a connection, or stops a request
  const failing = (error: Error) => api.GET('/api/info', { baseUrl: 'http://naqel.test', fetch: () => Promise.reject(error) }).catch((failure: unknown) => failure as Error)

  it("is said in the UI's language, not in the browser's words", async () => {
    const failure = await failing(new TypeError('Failed to fetch'))
    expect(failure).toMatchObject({ message: "Can't reach Naqel. Check the connection, then try again." })
    expect(wasCutOff(failure)).toBe(true)
    i18n.global.locale.value = 'de'
    try {
      expect(await failing(new TypeError('NetworkError when attempting to fetch resource.'))).toMatchObject({ message: 'Naqel ist nicht erreichbar. Prüfen Sie die Verbindung, und versuchen Sie es dann erneut.' })
    } finally {
      i18n.global.locale.value = 'en'
    }
  })

  it('is something else than a request that was stopped', async () => {
    const stopped = new DOMException('The operation was aborted.', 'AbortError')
    expect(await failing(stopped as unknown as Error)).toBe(stopped)
  })
})

describe("the server's errors", () => {
  it('are worded from the catalog where the server names their message', async () => {
    const error = await errorOf(problem({ code: 'NotFound', detail: 'There is no location nowhere', key: 'locations.notFound', arguments: { name: 'nowhere' } }))

    expect(error.code).toBe('NotFound')
    expect(error.message).toBe("Location nowhere doesn't exist")
    expect(error.key).toBe('locations.notFound')
    expect(error.args).toEqual({ name: 'nowhere' })
  })

  it("say what the server said when it names none, or one the catalog doesn't have", async () => {
    expect((await errorOf(problem({ code: 'Failed', detail: 'A plugin said so' }))).message).toBe('A plugin said so')
    expect((await errorOf(problem({ code: 'Failed', detail: 'Newer words', key: 'locations.fromTheFuture' }))).message).toBe('Newer words')
  })

  it('name the service to sign in to, where one needs an account', async () => {
    const error = await errorOf(problem({ code: 'SignInNeeded', detail: 'For members only', service: 'cloud' }, 422))

    expect([error.code, error.message, error.service]).toEqual(['SignInNeeded', 'For members only', 'cloud'])
    expect((await errorOf(problem({ code: 'Failed', detail: 'Something else' }))).service).toBeNull()
  })

  it("are worded in the UI's language, counting with its plurals, though the server says numbers as text", async () => {
    i18n.global.locale.value = 'ar'
    try {
      const error = await errorOf(
        problem({ code: 'InvalidState', detail: 'HTTP is used by 2 running transfers', key: 'plugins.inUse', arguments: { name: 'HTTP', count: '2', links: 'https://a.test/x' } }, 409),
      )

      expect(error.message).toBe('\u2068HTTP\u2069 مستخدَمة في عمليتي نقل جاريتين (\u2068https://a.test/x\u2069). أوقفها مؤقتًا أو انتظر حتى تنتهي، ثم حاول مجددًا.')
      expect(error.args).toEqual({ name: 'HTTP', count: '2', links: 'https://a.test/x' })
    } finally {
      i18n.global.locale.value = 'en'
    }
  })
})

describe('a message the server names', () => {
  it("is worded in the UI's language, and in the server's English without a key or for one the catalog doesn't have", () => {
    i18n.global.locale.value = 'de'
    try {
      expect(serverMessage('plugins.otherContract', { built: '2.0.0', current: '1.0.0' }, 'English')).toBe('Nicht kompatibel mit dieser Version von Naqel (benötigt Plugin-API 2.0.0, unterstützt 1.0.0)')
      expect(serverMessage(null, null, 'Its own words')).toBe('Its own words')
      expect(serverMessage('plugins.fromTheFuture', {}, 'Newer words')).toBe('Newer words')
    } finally {
      i18n.global.locale.value = 'en'
    }
  })
})
