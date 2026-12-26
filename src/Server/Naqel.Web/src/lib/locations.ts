import type { Complete } from '../api/client'
import { joinParts, t } from '../i18n'
import type { components } from '../api/schema'
import { translateSetting } from '../i18n/plugins'
import { bytes, clampPercent } from './format'

export type LocationInfo = Complete<components['schemas']['LocationInfo']>
export type StorageKindInfo = Complete<components['schemas']['StorageKindInfo']>
export type LocationItem = Complete<components['schemas']['LocationItem']>
export type TrashedItem = Complete<components['schemas']['TrashedItem']>
export type LocationTest = Complete<components['schemas']['LocationTest']>
export type LocationDetails = components['schemas']['LocationDetails']

/** A location's icon: a folder of the computer Naqel runs on, or another machine. */
export function iconOf(location: { kind: string }): string {
  return location.kind === 'folder' ? 'i-lucide-folder' : 'i-lucide-server'
}

/** How much room a location has, such as 12 GB free of 500 GB; null where its storage can't say. */
export function spaceText(details: LocationDetails | undefined): string | null {
  if (details?.available == null) return null
  return details.total == null
    ? t('locations.space.free', { free: bytes(details.available) })
    : t('locations.space.freeOf', { free: bytes(details.available), total: bytes(details.total) })
}

/** What holds a location: a disk, a share or a server, such as 10.0.0.2:/films (nfs4); null where its storage can't say. */
export function backendText(details: LocationDetails | undefined): string | null {
  const { backend, backendType } = details ?? {}
  // One without a name of its own, such as a container's own files, is named as its type
  return backend && backendType && backend !== backendType ? `${backend} (${backendType})` : backend || backendType || null
}

/** Its free space and what holds it, for a line about a location; null where its storage says neither. */
export const summaryOf = (details: LocationDetails | undefined): string | null => joinParts(spaceText(details), backendText(details)) || null

/** How much of a location is taken, from 0 to 100; null where its storage can't say. */
export function spaceTaken(details: LocationDetails | undefined): number | null {
  if (details?.available == null || !details.total) return null
  return clampPercent((1 - details.available / details.total) * 100)
}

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
