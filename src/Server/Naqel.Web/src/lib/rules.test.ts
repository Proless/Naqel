import { describe, expect, it } from 'vitest'
import { draftOf, ruleFrom, ruleSubject, ruleTarget, type DestinationRule } from './rules'

const rule = (values: Partial<DestinationRule>): DestinationRule => ({ destination: 'location://media/', folder: '', sites: [], locations: [], transferTypes: [], types: [], labels: [], enabled: true, hasPassword: false, ...values })
// Without the marks that keep a part's direction
const plain = (text: string) => text.replace(/[⁦-⁩]/g, '')

describe('a rule for where transfers go', () => {
  it('says what it is for and where they go', () => {
    const videos = rule({ types: ['Video', 'Audio'], sites: ['youtube.com'], locations: ['nas'], transferTypes: ['Download', 'Copy'], labels: ['work', 'films'], folder: 'videos/{channel}' })

    expect(plain(ruleSubject(videos))).toBe('Videos, Music · Download, Copy · youtube.com, nas · Labeled work, films')
    expect(ruleTarget(videos)).toBe('media/videos/{channel}')
    expect(ruleSubject(rule({}))).toBe('All transfers')
    expect(ruleTarget(rule({}))).toBe('media')
    expect(ruleTarget(rule({ destination: 'file:///srv/films/', folder: 'new' }))).toBe('file:///srv/films/new')
  })

  it('is edited as a location and a folder, and is the same when nothing is changed', () => {
    const kept = rule({ types: ['Video'], locations: ['nas'], transferTypes: ['Upload'], folder: 'films', enabled: false })

    expect(ruleFrom(draftOf(kept, undefined), false)).toEqual(kept)
    expect(draftOf(rule({ destination: 'location://media/all/', folder: '{type}' }), undefined)).toMatchObject({ location: 'location://media/', folder: 'all/{type}' })
    expect(draftOf(null, 'location://downloads/')).toEqual({ sites: [], locations: [], transferTypes: [], types: [], labels: [], location: 'location://downloads/', folder: '' })
  })
})
