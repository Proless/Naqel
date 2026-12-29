import { describe, expect, it } from 'vitest'
import { changesOf, choicesOf, draftOf, savedDraft, isChanged, isShown, resultOf, serverChanged, settingError, shownDrafts, typedValues, valuesOf, type SettingDefinition } from './settings'

const definition = (kind: SettingDefinition['kind'], more: Partial<SettingDefinition> = {}): SettingDefinition => ({
  key: 'key',
  title: 'Title',
  kind,
  description: null,
  default: null,
  choices: [],
  choiceTitles: {},
  choiceFacts: {},
  multiple: false,
  visibleWhen: null,
  required: false,
  multiline: false,
  group: null,
  advanced: false,
  isAddress: false,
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
    expect(settingError({ ...number, value: '1.5' })).toBe('Enter a whole number.')
    expect(settingError({ ...number, value: 'ten' })).toBe('Enter a whole number.')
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
  const token = draftOf(definition('Secret', { key: 'token', required: true, visibleWhen: { key: 'authentication', values: ['bearer'] } }))
  const user = draftOf(definition('Text', { key: 'user', visibleWhen: { key: 'authentication', values: ['basic'] } }))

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

describe('a plugin\'s settings being saved or tried', () => {
  const drafts = () => [
    draftOf(definition('Text', { key: 'url' }), 'https://ntfy.sh/a', true),
    draftOf(definition('Number', { key: 'ratio', default: '2' })),
    draftOf(definition('Secret', { key: 'token' }), null, true),
    draftOf(definition('Text', { key: 'title', default: 'Naqel' }), 'Mine', true),
  ]

  it('saves only what changed, all at once, a cleared one as null for its default and a secret only when typed', () => {
    const typed = drafts()
    expect(changesOf(typed)).toEqual({})
    typed[0]!.value = 'https://ntfy.sh/b'
    typed[1]!.value = ' 3 '
    typed[3]!.value = ''
    expect(changesOf(typed)).toEqual({ url: 'https://ntfy.sh/b', ratio: '3', title: null })
    typed[2]!.value = 'new'
    expect(changesOf(typed)).toEqual({ url: 'https://ntfy.sh/b', ratio: '3', title: null, token: 'new' })
  })

  it('are kept as they were sent once saved, so only what is typed after that is changed', () => {
    const [url, ratio, token, title] = drafts()
    url!.value = 'https://ntfy.sh/b'
    ratio!.value = ' 3 '
    token!.value = 'new'
    title!.value = ''
    const sent = changesOf([url!, ratio!, token!, title!])
    const saved = [url!, ratio!, token!, title!].map((draft) => savedDraft(draft, sent[draft.definition.key] ?? null))
    expect(saved.filter(isChanged)).toEqual([])
    expect(saved.map((draft) => [draft.value, draft.isSet])).toEqual([['https://ntfy.sh/b', true], ['3', true], ['', true], ['Naqel', false]])
    // Typed again while it was being saved
    url!.value = 'https://ntfy.sh/c'
    expect(savedDraft(url!, 'https://ntfy.sh/b')).toMatchObject({ value: 'https://ntfy.sh/c', original: 'https://ntfy.sh/b' })
    expect(isChanged(savedDraft(url!, 'https://ntfy.sh/b'))).toBe(true)
  })

  it('tries what is typed, saved or not, empty for a default, and a secret only when typed, so the kept one counts', () => {
    const typed = drafts()
    expect(typedValues(typed)).toEqual({ url: 'https://ntfy.sh/a', ratio: '2', title: 'Mine' })
    typed[3]!.value = ''
    typed[2]!.value = 'new'
    expect(typedValues(typed)).toEqual({ url: 'https://ntfy.sh/a', ratio: '2', title: '', token: 'new' })
  })
})

describe('the secrets of a server', () => {
  const kept = (url: string, more: Partial<SettingDefinition> = {}) => {
    const drafts = [
      draftOf(definition('Text', { key: 'url', isAddress: true }), 'https://nas.test/dav', true),
      draftOf(definition('Number', { key: 'port', isAddress: true, default: '22' })),
      draftOf(definition('Secret', { key: 'password', ...more }), null, true),
    ]
    drafts[0]!.value = url
    return drafts
  }

  it('are kept while it is the same server, whatever its folder', () => {
    for (const same of ['https://nas.test/dav', ' https://NAS.test:443/other ']) {
      expect(serverChanged(kept(same))).toBe(false)
      expect(valuesOf(kept(same))).not.toHaveProperty('password')
    }
  })

  it('are none for another server until they are typed again', () => {
    for (const other of ['https://evil.test/dav', 'http://nas.test/dav', 'https://nas.test:8443/dav']) {
      expect(serverChanged(kept(other))).toBe(true)
      expect(valuesOf(kept(other))).toMatchObject({ password: '' })
    }
    const port = kept('https://nas.test/dav', { required: true })
    port[1]!.value = '2222'
    expect(settingError(port[2]!, serverChanged(port))).toBe('Enter a value.')
    port[2]!.value = 'again'
    expect(valuesOf(port)).toEqual({ url: 'https://nas.test/dav', port: '2222', password: 'again' })
  })
})

describe('a choice', () => {
  const size = (number: number) => ({ key: 'size', title: 'Size', kind: 'Bytes' as const, number, text: null })

  it("shows each value by its name, with what there is to say about it", () => {
    const quality = definition('Choice', { choices: ['best', '1080p'], choiceTitles: { best: 'Best' }, choiceFacts: { '1080p': [{ key: 'fps', title: 'Frame rate', kind: 'Text', number: null, text: '60 fps' }, size(5e6)] } })
    expect(choicesOf(quality)).toEqual([
      { value: 'best', label: 'Best' },
      { value: '1080p', label: '1080p · 60 fps · 5 MB' },
    ])
  })

  it('can have several of its values where it says so, each one of its choices', () => {
    const several = definition('Choice', { choices: ['de', 'en'], multiple: true })
    expect(settingError(draftOf(several, 'de,en'))).toBeNull()
    expect(settingError(draftOf(several, 'de,fr'))).not.toBeNull()
    expect(settingError(draftOf({ ...several, multiple: false }, 'de,en'))).not.toBeNull()
  })
})
