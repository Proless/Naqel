import { describe, expect, it } from 'vitest'
import { i18n } from '../i18n'
import { errorOf, serverMessage } from './client'

const problem = (body: object, status = 404) =>
  new Response(JSON.stringify(body), { status, statusText: 'Not Found', headers: { 'content-type': 'application/problem+json' } })

describe("the server's errors", () => {
  it('are worded from the catalog where the server names their message', async () => {
    const error = await errorOf(problem({ code: 'NotFound', detail: 'There is no location nowhere', key: 'locations.notFound', arguments: { name: 'nowhere' } }))

    expect(error.code).toBe('NotFound')
    expect(error.message).toBe("There's no location nowhere")
    expect(error.key).toBe('locations.notFound')
    expect(error.args).toEqual({ name: 'nowhere' })
  })

  it("say what the server said when it names none, or one the catalog doesn't have", async () => {
    expect((await errorOf(problem({ code: 'Failed', detail: 'A plugin said so' }))).message).toBe('A plugin said so')
    expect((await errorOf(problem({ code: 'Failed', detail: 'Newer words', key: 'locations.fromTheFuture' }))).message).toBe('Newer words')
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
      expect(serverMessage('plugins.otherContract', { built: '2.0.0', current: '1.0.0' }, 'English')).toBe('Es ist für Version 2.0.0 der Plugin-Verträge gebaut, die dieses Naqel mit Version 1.0.0 nicht unterstützt')
      expect(serverMessage(null, null, 'Its own words')).toBe('Its own words')
      expect(serverMessage('plugins.fromTheFuture', {}, 'Newer words')).toBe('Newer words')
    } finally {
      i18n.global.locale.value = 'en'
    }
  })
})
