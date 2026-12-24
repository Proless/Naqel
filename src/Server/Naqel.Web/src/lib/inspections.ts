import { t } from '../i18n'
import { translateSetting } from '../i18n/plugins'
import { draftOf, isChanged, settingError, shownDrafts, valuesOf, type SettingDefinition, type SettingDraft } from './settings'
import { chosenAgain, itemsBlocks, itemsValue, type ItemsBlock, type PluginView } from './views'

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

/** What's chosen of each of a view's blocks of items, by key, keeping what was chosen before of what's still there. */
export function itemsChoices(view: PluginView | null | undefined, before: Readonly<Record<string, readonly string[]>> = {}): Record<string, string[]> {
  return Object.fromEntries(itemsBlocks(view).map((block) => [block.key, chosenAgain(block, before[block.key])]))
}

/** A block of items of which nothing is chosen, which the transfer can't be added with. */
export function nothingChosen(view: PluginView | null | undefined, chosen: Readonly<Record<string, readonly string[]>>): ItemsBlock | undefined {
  return itemsBlocks(view).find((block) => (chosen[block.key] ?? []).length === 0)
}

/**
 * What's chosen, by key, as the transfer is added with it: what shows is what it gets, but for what's left to the
 * settings, and what most leave as it is (`advanced`), unless it was changed; and nothing where a field that starts from
 * something was emptied, such as a preset's subtitles; and the items chosen of each block, unless that's all of them.
 */
export function inspectionValues(drafts: readonly SettingDraft[], view?: PluginView | null, chosen: Readonly<Record<string, readonly string[]>> = {}): Record<string, string> {
  const shown = shownDrafts(drafts)
  const untouched = new Set(shown.filter((draft) => draft.definition.advanced && !isChanged(draft)).map((draft) => draft.definition.key))
  const emptied = shown.filter((draft) => draft.value === '' && draft.definition.default).map((draft) => [draft.definition.key, ''] as const)
  const fields = [...Object.entries(valuesOf([...drafts])).filter(([key, value]) => value !== AS_SETTING && !untouched.has(key)), ...emptied]
  const items = itemsBlocks(view).flatMap((block) => {
    const value = itemsValue(block, chosen[block.key] ?? [])
    return value === undefined ? [] : [[block.key, value] as const]
  })
  return Object.fromEntries([...fields, ...items])
}

// What the address of a web page ends in, where it ends in anything
const pageExtensions = new Set(['htm', 'html', 'xhtml', 'shtml', 'php', 'asp', 'aspx', 'jsp', 'cfm'])

/**
 * Whether a link may be to a web page rather than to a file, from its address alone: one that ends in no file's extension,
 * or in a page's. Nothing is asked of its site.
 */
export function mayBePage(link: string): boolean {
  try {
    const { protocol, pathname } = new URL(link)
    const extension = /\.([a-z0-9]{1,8})$/i.exec(pathname.slice(pathname.lastIndexOf('/') + 1))?.[1]
    return (protocol === 'http:' || protocol === 'https:') && (extension === undefined || pageExtensions.has(extension.toLowerCase()))
  } catch {
    return false
  }
}
