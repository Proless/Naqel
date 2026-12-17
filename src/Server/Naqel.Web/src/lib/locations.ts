import type { Complete } from '../api/client'
import { t } from '../i18n'
import type { components } from '../api/schema'
import { translateSetting } from '../i18n/plugins'
import { bytes } from './format'

export type LocationInfo = Complete<components['schemas']['LocationInfo']>
export type StorageKindInfo = Complete<components['schemas']['StorageKindInfo']>
export type LocationItem = Complete<components['schemas']['LocationItem']>
export type WriteMode = components['schemas']['WriteMode']
export type LocationTest = Complete<components['schemas']['LocationTest']>
export type LocationSpace = components['schemas']['LocationSpace']

/** How much room a location has, such as 12 GB free of 500 GB; null where its storage can't say. */
export function spaceText(space: LocationSpace | undefined): string | null {
  if (space?.available == null) return null
  return space.total == null
    ? t('locations.space.free', { free: bytes(space.available) })
    : t('locations.space.freeOf', { free: bytes(space.available), total: bytes(space.total) })
}

/** What happens when a file is already there, in words, as the location's form offers it. */
export const writeModes: { value: WriteMode; readonly label: string; readonly description: string }[] = (['Overwrite', 'KeepBoth', 'Fail'] as const).map(
  (value) => ({
    value,
    get label() {
      return t(`locations.modes.${value}.label`)
    },
    get description() {
      return t(`locations.modes.${value}.description`)
    },
  }),
)

/**
 * Why a name can't be a new location's, or null. A name is the host of its links, so it's what a host may be, as the
 * manager checks: lowercase letters, digits and hyphens, starting and ending with a letter or digit.
 */
export function locationNameError(name: string, existing: readonly { name: string }[]): string | null {
  if (!name) {
    return t('locations.name.empty')
  }
  if (!/^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$/.test(name)) {
    return /[A-Z]/.test(name) && /^[a-z0-9-]+$/i.test(name)
      ? t('locations.name.lowercase')
      : t('locations.name.form')
  }
  if (existing.some((location) => location.name.toLowerCase() === name.toLowerCase())) {
    return t('locations.name.taken')
  }
  return null
}

/** A location's settings to show, such as its folder, by their titles where its kind has them. */
export function describeSettings(location: LocationInfo, kinds: readonly StorageKindInfo[]): { title: string; value: string }[] {
  const kind = kinds.find((each) => each.kind === location.kind)
  return Object.entries(location.settings).map(([key, value]) => {
    const definition = kind?.settings.find((each) => each.key === key)
    return { title: definition ? translateSetting(definition, kind!.pluginId, `storageKinds.${kind!.kind}.settings`).title : key, value }
  })
}
