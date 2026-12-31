import { describe, expect, it } from 'vitest'
import type { ResolverInfo } from '../stores/resolvers'
import { choicesFor, movedOrder } from './resolvers'

const resolver = (name: string, acceptsAnyLink = false): ResolverInfo => ({ name, title: name, engine: name, pluginId: null, service: null, acceptsAnyLink, needs: 'Transfers', transferSettings: [] })
const all = [resolver('bittorrent'), resolver('ytdlp', true), resolver('real-debrid'), resolver('naqel')]

describe('the resolvers to choose from', () => {
  it('are those that take the link, in their order, and for a web address those for any', () => {
    expect(choicesFor('magnet:?xt=a', { names: ['real-debrid', 'bittorrent'], automatic: 'bittorrent' }, all)).toEqual(['bittorrent', 'real-debrid'])
    expect(choicesFor('https://example.test/a.iso', { names: ['naqel'], automatic: 'naqel' }, all)).toEqual(['ytdlp', 'naqel'])
    expect(choicesFor('magnet:?xt=a', undefined, all)).toEqual([])
  })
})

describe('moving a resolver', () => {
  const shown = ['bittorrent', 'ytdlp', 'real-debrid', 'naqel']

  it('names all of them from then on', () => {
    expect(movedOrder([], shown, 'real-debrid', -1)).toEqual(['bittorrent', 'real-debrid', 'ytdlp', 'naqel'])
    expect(movedOrder(shown, shown, 'bittorrent', 1)).toEqual(['ytdlp', 'bittorrent', 'real-debrid', 'naqel'])
  })

  it('goes nowhere past the ends', () => {
    expect(movedOrder(shown, shown, 'bittorrent', -1)).toEqual(shown)
    expect(movedOrder(shown, shown, 'naqel', 1)).toEqual(shown)
  })

  it('keeps the place of one whose plugin is away', () => {
    expect(movedOrder(['gone', 'naqel', 'away', 'ytdlp'], ['naqel', 'ytdlp'], 'ytdlp', -1)).toEqual(['gone', 'ytdlp', 'naqel', 'away'])
  })
})
