import { describe, expect, it } from 'vitest'
import { parseStoredLanguage, resolveLanguage } from './language'

const supported = ['en', 'ar', 'de']

describe('resolving the UI language', () => {
  it('is the selected one, when it is supported', () => {
    expect(resolveLanguage('ar', ['de-DE'], supported)).toBe('ar')
    expect(resolveLanguage('de-AT', ['en'], supported)).toBe('de')
  })

  it("is the browser's first supported one, by its tag or its primary subtag, when none is selected", () => {
    expect(resolveLanguage(null, ['fr-FR', 'de-CH', 'en'], supported)).toBe('de')
    expect(resolveLanguage(undefined, ['ar-EG'], supported)).toBe('ar')
  })

  it("is the browser's, then English, when the selected one isn't supported", () => {
    expect(resolveLanguage('fr', ['de-DE'], supported)).toBe('de')
    expect(resolveLanguage('fr', ['ja'], supported)).toBe('en')
    expect(resolveLanguage(null, [], supported)).toBe('en')
  })
})

describe('parsing the stored language', () => {
  it('accepts only a language tag with a text direction', () => {
    expect(parseStoredLanguage('{"language":"ar","dir":"rtl"}')).toEqual({ language: 'ar', dir: 'rtl' })
    expect(parseStoredLanguage('{"language":"ar","dir":"up"}')).toBeNull()
    expect(parseStoredLanguage('ar')).toBeNull()
    expect(parseStoredLanguage(null)).toBeNull()
  })
})
