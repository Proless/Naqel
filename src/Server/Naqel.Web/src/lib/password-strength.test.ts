import { describe, expect, it } from 'vitest'
import { passwordStrength } from './password-strength'

describe('passwordStrength', () => {
  it('is nothing for no password', () => {
    expect(passwordStrength('')).toBeNull()
  })

  it('finds short passwords weak', () => {
    expect(passwordStrength('a')).toBe('weak')
    expect(passwordStrength('k9#x')).toBe('weak')
  })

  it('finds well-known passwords weak, written with lookalikes and digits too', () => {
    for (const password of ['password', 'Password1', 'p@ssw0rd', 'P@ssw0rd!', 'admin', '123admin', 'qwertz', 'LetMeIn']) {
      expect(passwordStrength(password), password).toBe('weak')
    }
  })

  it('counts repeats and runs for little', () => {
    expect(passwordStrength('aaaaaaaaaaaaaaaa')).toBe('weak')
    expect(passwordStrength('12345678901234')).toBe('weak')
    expect(passwordStrength('abcdefghijklmnop')).toBe('weak')
    expect(passwordStrength('zyxwvutsrqponm')).toBe('weak')
  })

  it('grows with length and kinds of characters', () => {
    expect(passwordStrength('mvkqtrzb')).toBe('fair')
    expect(passwordStrength('mvkQtr7z')).toBe('good')
    expect(passwordStrength('mvkQ-tr7z%Lw!')).toBe('strong')
    expect(passwordStrength('correct horse battery staple')).toBe('strong')
  })

  it('takes letters of other scripts into account', () => {
    expect(passwordStrength('كلمة')).toBe('weak')
    expect(passwordStrength('كلمة سرية طويلة جدا')).toBe('strong')
  })

  it('counts a well-known word inside a longer password as one character', () => {
    expect(passwordStrength('mypassword')).toBe('weak')
  })
})
