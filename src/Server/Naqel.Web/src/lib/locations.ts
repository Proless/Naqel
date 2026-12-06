import type { Complete } from '../api/client'
import type { components } from '../api/schema'

export type LocationInfo = Complete<components['schemas']['LocationInfo']>
export type StorageKindInfo = Complete<components['schemas']['StorageKindInfo']>
export type LocationItem = Complete<components['schemas']['LocationItem']>
export type WriteMode = components['schemas']['WriteMode']

/** What happens when a file is already there, in words, as the location's form offers it. */
export const writeModes: { value: WriteMode; label: string; description: string }[] = [
  { value: 'Overwrite', label: 'Replace it', description: 'The new file takes the place of the one there.' },
  { value: 'KeepBoth', label: 'Keep both', description: 'The new file gets a number added to its name.' },
  { value: 'Fail', label: 'Fail the transfer', description: 'The file there stays, and the transfer fails.' },
]

/**
 * Why a name can't be a new location's, or null. A name is the host of its links, so it's what a host may be, as the
 * manager checks: lowercase letters, digits and hyphens, starting and ending with a letter or digit.
 */
export function locationNameError(name: string, existing: readonly { name: string }[]): string | null {
  if (!name) {
    return 'Give it a name.'
  }
  if (!/^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$/.test(name)) {
    return /[A-Z]/.test(name) && /^[a-z0-9-]+$/i.test(name)
      ? 'Use lowercase letters.'
      : 'Use lowercase letters, digits and hyphens, starting and ending with a letter or digit.'
  }
  if (existing.some((location) => location.name.toLowerCase() === name.toLowerCase())) {
    return 'A location has this name already.'
  }
  return null
}

/** A location's settings to show, such as its folder, by their titles where its kind has them. */
export function describeSettings(location: LocationInfo, kinds: readonly StorageKindInfo[]): { title: string; value: string }[] {
  const definitions = kinds.find((kind) => kind.kind === location.kind)?.settings ?? []
  return Object.entries(location.settings).map(([key, value]) => ({
    title: definitions.find((definition) => definition.key === key)?.title ?? key,
    value,
  }))
}
