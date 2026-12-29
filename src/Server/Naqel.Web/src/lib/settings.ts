import type { Complete } from '../api/client'
import { joinParts, t } from '../i18n'
import { factValue } from './facts'
import type { components } from '../api/schema'

export type SettingDefinition = Complete<components['schemas']['SettingDefinition']>
export type SettingValue = Complete<components['schemas']['SettingValue']>

/**
 * A setting being edited, as the desktop's SettingEditorViewModel has it: the text typed, from the value kept or the
 * default. A secret's value is never shown, so its field starts empty and is changed only by typing a new one.
 */
export interface SettingDraft {
  definition: SettingDefinition
  value: string
  /** What it was when editing started, null for the default. */
  original: string | null
  /** Whether it's set, rather than at its default; a secret that's set needs nothing typed. */
  isSet: boolean
}

export function draftOf(definition: SettingDefinition, value: string | null = null, isSet = false): SettingDraft {
  return {
    definition,
    value: value ?? (definition.kind === 'Secret' ? '' : (definition.default ?? '')),
    original: value,
    isSet,
  }
}

/** Of a URL, its server and whether it's encrypted; anything else is the server's name or port itself, as Naqel compares them. */
function serverOf(address: string): string {
  const text = address.trim()
  if (text.includes('://') && URL.canParse(text)) {
    const url = new URL(text)
    return `${url.protocol}//${url.host}`
  }
  return text.toLowerCase()
}

/**
 * Whether what's typed is for another server than what's kept, such as a location's or a webhook's: the secrets kept are
 * then not used any more, so they never reach a server they weren't given for.
 */
export function serverChanged(drafts: readonly SettingDraft[]): boolean {
  return drafts.some(({ definition, value, original }) => {
    const known = definition.default ?? ''
    return definition.isAddress && serverOf(value || known) !== serverOf(original ?? known)
  })
}

/** Why what's typed can't be kept, or null; a secret that's needed has to be typed again for another server. */
export function settingError(draft: SettingDraft, otherServer = false): string | null {
  const { definition, value } = draft
  if (!value.trim()) {
    return definition.required && !(definition.kind === 'Secret' && draft.isSet && !otherServer) ? t('settings.field.needed') : null
  }
  if (definition.kind === 'Number' && !/^-?\d+$/.test(value.trim())) {
    return t('settings.field.wholeNumber')
  }
  if (definition.kind === 'Choice' && definition.choices.length > 0 && !(definition.multiple ? chosenOf(value) : [value]).every((choice) => definition.choices.includes(choice))) {
    return t('settings.field.chooseOne')
  }
  return null
}

/** A choice's values, each by its name and what there is to say about it, such as a quality's size: 1080p · 60 fps · 120 MB. */
export function choicesOf(definition: SettingDefinition): { label: string; value: string }[] {
  return definition.choices.map((choice) => ({
    label: joinParts(definition.choiceTitles[choice] ?? choice, ...(definition.choiceFacts?.[choice] ?? []).map((fact) => factValue(fact))),
    value: choice,
  }))
}

/** The values chosen of a choice that can have several, which are kept separated by commas. */
export function chosenOf(value: string): string[] {
  return value.split(',').filter(Boolean)
}

/** Whether it differs from what's kept: a secret when something's typed, any other from its value or default. */
export function isChanged(draft: SettingDraft): boolean {
  return draft.definition.kind === 'Secret' ? draft.value !== '' : draft.value !== (draft.original ?? draft.definition.default ?? '')
}

/** The value to send: null for nothing typed, which returns a setting to its default. */
export function resultOf(draft: SettingDraft): string | null {
  const value = draft.definition.kind === 'Number' ? draft.value.trim() : draft.value
  return value === '' ? null : value
}

/**
 * Whether a setting applies, and so is shown, with what's typed in its set: always, unless it's shown only while another
 * has some values (`visibleWhen`), such as a token while the authentication is a bearer token.
 */
export function isShown(draft: SettingDraft, drafts: readonly SettingDraft[]): boolean {
  const condition = draft.definition.visibleWhen
  if (!condition) return true
  const other = drafts.find((each) => each.definition.key === condition.key)
  return other !== undefined && condition.values.includes(other.value)
}

/** The settings of a set that apply with what's typed, in order. */
export function shownDrafts<T extends SettingDraft>(drafts: readonly T[]): T[] {
  return drafts.filter((draft) => isShown(draft, drafts))
}

/**
 * The settings typed, by key, as a location's kind or a plugin's entry takes them: only those that apply and have a
 * value; a secret not typed again is left out, so it's kept, or empty, for none, where they're for another server.
 */
export function valuesOf(drafts: SettingDraft[]): Record<string, string> {
  const otherServer = serverChanged(drafts)
  return Object.fromEntries(
    shownDrafts(drafts).flatMap((draft) => {
      const value = resultOf(draft) ?? (otherServer && draft.definition.kind === 'Secret' && draft.isSet ? '' : null)
      return value === null ? [] : [[draft.definition.key, value]]
    }),
  )
}

/**
 * The settings typed, by key, as an action on a plugin's own settings takes them, saved or not: each with what's typed,
 * empty for its default, and a secret only when something's typed, so one not typed again is as it's kept.
 */
export function typedValues(drafts: SettingDraft[]): Record<string, string> {
  return Object.fromEntries(
    drafts.flatMap((draft) => (draft.definition.kind === 'Secret' && draft.value === '' ? [] : [[draft.definition.key, resultOf(draft) ?? '']])),
  )
}

/**
 * The setting as it is once a value was saved, the value it was sent or null for its default, so it counts as changed
 * again only when what's typed differs from that: a secret is set, and empty again, once one was sent.
 */
export function savedDraft(draft: SettingDraft, sent: string | null): SettingDraft {
  // Typed again since it was sent, it stays as it's typed, and changed
  const untouched = draft.definition.kind === 'Secret' ? draft.value === (sent ?? '') : resultOf(draft) === sent
  if (draft.definition.kind === 'Secret') {
    return { ...draft, value: untouched ? '' : draft.value, isSet: draft.isSet || sent !== null }
  }
  return { ...draft, value: untouched ? (sent ?? draft.definition.default ?? '') : draft.value, original: sent, isSet: sent !== null }
}

/** The changes to save, by key: each setting that changed, with its value, or null for its default. */
export function changesOf(drafts: SettingDraft[]): Record<string, string | null> {
  return Object.fromEntries(drafts.filter(isChanged).map((draft) => [draft.definition.key, resultOf(draft)]))
}
