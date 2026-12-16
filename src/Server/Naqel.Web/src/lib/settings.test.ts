import { describe, expect, it } from 'vitest'
import { draftOf, isChanged, isShown, resultOf, settingError, shownDrafts, valuesOf, type SettingDefinition } from './settings'

const definition = (kind: SettingDefinition['kind'], more: Partial<SettingDefinition> = {}): SettingDefinition => ({
  key: 'key',
  title: 'Title',
  kind,
  description: null,
  default: null,
  choices: [],
  choiceTitles: {},
  shownWhen: null,
  required: false,
  ...more,
})

describe('a setting being edited', () => {
  it('starts from its value, or its default, but a secret always empty', () => {
    expect(draftOf(definition('Text', { default: 'a' })).value).toBe('a')
    expect(draftOf(definition('Text', { default: 'a' }), 'b', true).value).toBe('b')
    expect(draftOf(definition('Secret', { default: 'a' })).value).toBe('')
  })

  it('needs a value when it is required, unless it is a secret already set', () => {
    expect(settingError(draftOf(definition('Text', { required: true })))).toBe('Enter a value.')
    expect(settingError({ ...draftOf(definition('Text', { required: true })), value: '  ' })).toBe('Enter a value.')
    expect(settingError(draftOf(definition('Secret', { required: true }), null, true))).toBeNull()
    expect(settingError(draftOf(definition('Text')))).toBeNull()
  })

  it('takes whole numbers for a number, and only its choices for a choice', () => {
    const number = draftOf(definition('Number'))
    expect(settingError({ ...number, value: '12' })).toBeNull()
    expect(settingError({ ...number, value: ' -3 ' })).toBeNull()
    expect(settingError({ ...number, value: '1.5' })).toBe('Type a whole number.')
    expect(settingError({ ...number, value: 'ten' })).toBe('Type a whole number.')
    const choice = draftOf(definition('Choice', { choices: ['low', 'high'] }))
    expect(settingError({ ...choice, value: 'high' })).toBeNull()
    expect(settingError({ ...choice, value: 'medium' })).toBe('Choose a value.')
  })

  it('is changed when it differs from what is kept, and a secret when something is typed', () => {
    const text = draftOf(definition('Text', { default: 'a' }))
    expect(isChanged(text)).toBe(false)
    expect(isChanged({ ...text, value: 'b' })).toBe(true)
    const set = draftOf(definition('Text', { default: 'a' }), 'b', true)
    expect(isChanged(set)).toBe(false)
    expect(isChanged({ ...set, value: 'a' })).toBe(true)
    const secret = draftOf(definition('Secret'), null, true)
    expect(isChanged(secret)).toBe(false)
    expect(isChanged({ ...secret, value: 'new' })).toBe(true)
  })

  it('sends null for nothing typed, and only the values typed for a location', () => {
    expect(resultOf(draftOf(definition('Text')))).toBeNull()
    expect(resultOf({ ...draftOf(definition('Number')), value: ' 4 ' })).toBe('4')
    expect(
      valuesOf([
        { ...draftOf(definition('Text', { key: 'path' })), value: '/downloads' },
        draftOf(definition('Secret', { key: 'token' })),
      ]),
    ).toEqual({ path: '/downloads' })
  })
})

describe('a setting that applies only while another has some values', () => {
  const authentication = draftOf(definition('Choice', { key: 'authentication', default: 'none', choices: ['none', 'bearer', 'basic'] }))
  const token = draftOf(definition('Secret', { key: 'token', required: true, shownWhen: { key: 'authentication', values: ['bearer'] } }))
  const user = draftOf(definition('Text', { key: 'user', shownWhen: { key: 'authentication', values: ['basic'] } }))

  it('is shown only then, with the other at its default until it is chosen', () => {
    const drafts = [authentication, { ...token, value: 't0ken' }, { ...user, value: 'naqel' }]
    expect(shownDrafts(drafts).map((draft) => draft.definition.key)).toEqual(['authentication'])
    const bearer = [{ ...authentication, value: 'bearer' }, ...drafts.slice(1)]
    expect(isShown(bearer[1]!, bearer)).toBe(true)
    expect(isShown(bearer[2]!, bearer)).toBe(false)
    expect(isShown(token, [token])).toBe(false)
  })

  it('is sent only then, so what was typed for another choice is left out', () => {
    const drafts = [{ ...authentication, value: 'basic' }, { ...token, value: 't0ken' }, { ...user, value: 'naqel' }]
    expect(valuesOf(drafts)).toEqual({ authentication: 'basic', user: 'naqel' })
  })
})
