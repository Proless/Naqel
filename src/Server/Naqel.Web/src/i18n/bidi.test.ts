import { en as nuxtEn } from '@nuxt/ui/locale'
import { afterEach, beforeEach, describe, expect, it } from 'vitest'
import { i18n, joinParts, bidiIsolate, languages, t, type Language, type LanguageInfo } from '.'

// A language written right to left, speaking English's messages, until Naqel speaks one of its own
const table = languages as Record<string, LanguageInfo>
const fsi = '⁨'
const pdi = '⁩'

describe('data in a line of words', () => {
  describe('written left to right', () => {
    it('stays as it is', () => {
      expect(bidiIsolate('location://downloads/')).toBe('location://downloads/')
      expect(joinParts('archive.example.org', '', null, '3 GB')).toBe('archive.example.org · 3 GB')
      expect(t('server.locations.notFound', { name: 'media/' })).toBe("Location media/ doesn't exist")
    })
  })

  describe('written right to left', () => {
    beforeEach(() => {
      table.rtl = { name: 'Right to left', dir: 'rtl', ui: nuxtEn }
      i18n.global.locale.value = 'rtl' as Language
    })
    afterEach(() => {
      i18n.global.locale.value = 'en'
      delete table.rtl
    })

    it('is kept whole between FSI and PDI, so its neutral ends stay with it', () => {
      expect(bidiIsolate('location://downloads/')).toBe(`${fsi}location://downloads/${pdi}`)
      expect(bidiIsolate('')).toBe('')
    })

    it('keeps each part of a line whole, leaving out the empty ones', () => {
      expect(joinParts('archive.example.org', '', false, '3 GB')).toBe(`${fsi}archive.example.org${pdi} · ${fsi}3 GB${pdi}`)
    })

    it('keeps a message’s text arguments whole, but not its numbers, which ICU formats', () => {
      expect(t('server.locations.notFound', { name: 'media/' })).toBe(`Location ${fsi}media/${pdi} doesn't exist`)
      expect(t('server.plugins.inUse', { name: 'HTTP', count: 2, links: 'https://a.test/x' })).toContain(`${fsi}HTTP${pdi} is used by 2 running transfers`)
    })
  })
})
