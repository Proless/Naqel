import type { Complete } from '../api/client'
import { t } from '../i18n'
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

/** Why what's typed can't be kept, or null. */
export function settingError(draft: SettingDraft): string | null {
  const { definition, value } = draft
  if (!value.trim()) {
    return definition.required && !(definition.kind === 'Secret' && draft.isSet) ? t('settings.field.needed') : null
  }
  if (definition.kind === 'Number' && !/^-?\d+$/.test(value.trim())) {
    return t('settings.field.wholeNumber')
  }
  if (definition.kind === 'Choice' && definition.choices.length > 0 && !definition.choices.includes(value)) {
    return t('settings.field.chooseOne')
  }
  return null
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

/** The settings typed, by key, as a location's kind takes them: only those with a value. */
export function valuesOf(drafts: SettingDraft[]): Record<string, string> {
  return Object.fromEntries(drafts.flatMap((draft) => (resultOf(draft) === null ? [] : [[draft.definition.key, resultOf(draft)!]])))
}
