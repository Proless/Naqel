import type { Complete } from '../api/client'
import type { components } from '../api/schema'
import { t } from '../i18n'
import { translateSetting } from '../i18n/plugins'
import { draftOf, isChanged, settingError, valuesOf, type SettingDefinition, type SettingDraft } from './settings'

/** What an engine found out about a link before its transfer is added, and the settings it asks for it with. */
export type LinkInspection = Complete<components['schemas']['LinkInspection']>

// The choice of one that has no default: whatever the plugin's settings say
const AS_SETTING = '__setting__'

/**
 * The fields for a link's transfer, from the settings its engine offers for it, in its plugin's words: each from its
 * default, a choice without one from As in the settings, or as chosen before where the engine looked again and that can
 * still be chosen. A secret isn't one a transfer chooses, nor a choice with nothing to choose from.
 */
export function inspectionDrafts(definitions: readonly SettingDefinition[], pluginId: string | null, before: readonly SettingDraft[] = []): SettingDraft[] {
  return definitions
    .filter((definition) => definition.kind !== 'Secret' && (definition.kind !== 'Choice' || definition.choices.length > 0))
    .map((definition) => {
      const translated = translateSetting(definition, pluginId, 'jobSettings')
      const draft =
        translated.kind === 'Choice' && translated.default == null && !translated.multiple
          ? draftOf({ ...translated, default: AS_SETTING, choices: [AS_SETTING, ...translated.choices], choiceTitles: { ...translated.choiceTitles, [AS_SETTING]: t('transfers.adding.asSetting') } })
          : draftOf(translated)
      const chosen = before.find((each) => each.definition.key === definition.key)
      const kept = chosen && isChanged(chosen) ? { ...draft, value: chosen.value } : draft
      return settingError(kept) ? draft : kept
    })
}

/** What's chosen, by key, as the transfer is added with it: what shows is what it gets, but for what's left to the settings. */
export function inspectionValues(drafts: readonly SettingDraft[]): Record<string, string> {
  return Object.fromEntries(Object.entries(valuesOf([...drafts])).filter(([, value]) => value !== AS_SETTING))
}
