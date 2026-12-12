import { describe, expect, it } from 'vitest'
import { errorOf } from './client'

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
})
