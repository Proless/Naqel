import { describe, expect, it } from 'vitest'
import { rememberedLanguage, resolveLanguage } from './language'

const spoken = ['en', 'ar', 'de']

describe('the language spoken', () => {
  it('is the one chosen, when Naqel speaks it', () => {
    expect(resolveLanguage('ar', ['de-DE'], spoken)).toBe('ar')
    expect(resolveLanguage('de-AT', ['en'], spoken)).toBe('de')
  })

  it("is the browser's first that Naqel speaks, by its tag or its language, when none is chosen", () => {
    expect(resolveLanguage(null, ['fr-FR', 'de-CH', 'en'], spoken)).toBe('de')
    expect(resolveLanguage(undefined, ['ar-EG'], spoken)).toBe('ar')
  })

  it("is the browser's, then English, when the one chosen isn't spoken", () => {
    expect(resolveLanguage('fr', ['de-DE'], spoken)).toBe('de')
    expect(resolveLanguage('fr', ['ja'], spoken)).toBe('en')
    expect(resolveLanguage(null, [], spoken)).toBe('en')
  })
})

describe('the language remembered', () => {
  it('reads only as a language and its direction', () => {
    expect(rememberedLanguage('{"language":"ar","dir":"rtl"}')).toEqual({ language: 'ar', dir: 'rtl' })
    expect(rememberedLanguage('{"language":"ar","dir":"up"}')).toBeNull()
    expect(rememberedLanguage('ar')).toBeNull()
    expect(rememberedLanguage(null)).toBeNull()
  })
})
