import { describe, expect, it } from 'vitest'
import { wideFields } from './field-layout'

const text = { kind: 'Text' } as const
const secret = { kind: 'Secret' } as const
const number = { kind: 'Number' } as const
const choice = { kind: 'Choice' } as const
const flag = { kind: 'Boolean' } as const
const key = { kind: 'Secret', multiline: true } as const

describe('the fields of a grid that take its whole width', () => {
  it('are none of an even number, and a field alone', () => {
    expect(wideFields([])).toEqual([])
    expect(wideFields([text, choice])).toEqual([false, false])
    expect(wideFields([text])).toEqual([true])
  })

  it('leave a password beside its user name, and a port beside its server', () => {
    // An address, a user name, a password
    expect(wideFields([text, text, secret])).toEqual([true, false, false])
    // A server, a port, a folder, a user name, a password
    expect(wideFields([text, number, text, text, secret])).toEqual([false, false, true, false, false])
  })

  it('are those of several lines, with those before and after paired on their own', () => {
    expect(wideFields([text, number, text, secret, key, secret, text, text])).toEqual([false, false, false, false, true, true, false, false])
  })

  it('never have a switch beside a field with a label above it', () => {
    expect(wideFields([text, text, secret, flag, flag])).toEqual([true, false, false, false, false])
    expect(wideFields([text, flag])).toEqual([true, true])
  })
})
