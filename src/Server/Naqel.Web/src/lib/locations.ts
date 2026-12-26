import type { Complete } from '../api/client'
import { shallowRef } from 'vue'
import { joinParts, t } from '../i18n'
import type { components } from '../api/schema'
import { translateSetting } from '../i18n/plugins'
import { slugOf } from './addresses'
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

// What the user calls each location, by its name in links, as the store listed them last; a transfer has only its link
const titles = shallowRef<Record<string, string>>({})

export function setLocationTitles(locations: readonly { name: string; title: string }[]): void {
  titles.value = Object.fromEntries(locations.map(({ name, title }) => [name, title]))
}

/** What the user calls the location with this name in links, or the name itself for one that's gone or not listed yet. */
export const locationTitle = (name: string): string => titles.value[name] ?? name

/** Why the user can't call a location this, or null: every other one is called something else. */
export function locationTitleError(title: string, others: readonly { title: string }[]): string | null {
  if (!title.trim()) return t('locations.name.empty')
  return others.some((location) => location.title.toLowerCase() === title.trim().toLowerCase()) ? t('locations.name.taken') : null
}

// As long as the server makes one, with room for a number after it
const SHORT_NAME_LETTERS = 58

/** The short name, the one in links, that the server gives a location called this: from its name, with a number where it's taken. */
export function shortNameFor(title: string, taken: readonly string[]): string {
  const wanted = slugOf(title).slice(0, SHORT_NAME_LETTERS).replace(/-$/, '') || 'location'
  let free = wanted
  for (let number = 2; taken.includes(free); number++) free = `${wanted}-${number}`
  return free
}

/** Why a location can't have this short name, or null. */
export function shortNameError(name: string, taken: readonly string[]): string | null {
  if (!/^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$/.test(name)) return t('locations.name.shortInvalid')
  return taken.includes(name) ? t('locations.name.shortTaken') : null
}

/** Why a location can't be used now, in a word or two and in full, where the share or disk its folder was on isn't there; null where it is. */
export function missingText(details: LocationDetails | undefined): { badge: string; why: string } | null {
  if (!details?.missing) return null
  return details.silent
    ? { badge: t('locations.missing.silent'), why: t('locations.missing.whySilent', { backend: details.missing }) }
    : { badge: t('locations.missing.badge'), why: t('locations.missing.why', { backend: details.missing }) }
}

/** A location's settings to show, such as its folder, by their titles where its kind has them. */
export function describeSettings(location: LocationInfo, kinds: readonly StorageKindInfo[]): { title: string; value: string }[] {
  const kind = kinds.find((each) => each.kind === location.kind)
  return Object.entries(location.settings).map(([key, value]) => {
    const definition = kind?.settings.find((each) => each.key === key)
    return { title: definition ? translateSetting(definition, kind!.pluginId, `storageKinds.${kind!.kind}.settings`).title : key, value }
  })
}
