import { describe, expect, it } from 'vitest'
import { notAdded } from './new-transfers'

describe('what of New could not be added', () => {
  const one = (link: string) => ({ link, transfers: [{ reference: link }] })
  const list = { link: 'list', transfers: [{ reference: 'a' }, { reference: 'b' }] }

  it('is each link that failed, and why', () => {
    expect(notAdded([one('x'), one('y')], [{}, { error: 'Why', code: 'UnsupportedLink' }])).toEqual([{ what: 'y', error: 'Why', code: 'UnsupportedLink' }])
    expect(notAdded([one('x')], [{}])).toEqual([])
  })

  it('is a list itself where none of it was added, and otherwise those of it that failed', () => {
    expect(notAdded([list, one('x')], [{ error: 'No' }, { error: 'Neither' }, {}])).toEqual([{ what: 'list', error: 'No', code: undefined }])
    expect(notAdded([one('x'), list], [{}, {}, { error: 'Not b' }])).toEqual([{ what: 'b', error: 'Not b', code: undefined }])
    // Nothing chosen of it
    expect(notAdded([{ link: 'list', transfers: [] }, one('x')], [{ error: 'No' }])).toEqual([{ what: 'x', error: 'No', code: undefined }])
  })
})
