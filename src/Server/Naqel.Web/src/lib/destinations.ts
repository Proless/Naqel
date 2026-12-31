import type { TransferInfo } from '../api/client'

/** Where a destination in a location is: the location, and the folder in it, empty for the location itself. */
export interface Place {
  /** The location's name. */
  name: string
  /** The location itself, as a transfer names it: location://media/ */
  location: string
  /** The folder in it, such as films/2026. */
  folder: string
}

/** The place a destination names, or null for one that isn't in a location, such as a link or a folder of the computer. */
export function placeOf(destination: string | null | undefined): Place | null {
  if (!destination) return null
  try {
    const url = new URL(destination)
    if (url.protocol !== 'location:' || !url.hostname) return null
    return { name: url.hostname, location: `location://${url.hostname}/`, folder: folderFrom(url.pathname.split('/').map(decodeURIComponent)) }
  } catch {
    return null
  }
}

/** A folder of a location as a transfer names it, location://media/films/2026/, or the location itself for none. */
export function destinationIn(name: string, folder: string): string {
  const parts = cleanFolder(folder).split('/').filter(Boolean)
  return [`location://${name}`, ...parts.map(encodeURIComponent), ''].join('/')
}

/**
 * A folder as typed, as a path in a location: either slash, none at its ends, no spaces around a name, and without . and
 * .., which would lead out of where it says.
 */
export function cleanFolder(typed: string): string {
  return folderFrom(typed.split(/[\\/]/))
}

const folderFrom = (parts: string[]) =>
  parts
    .map((part) => part.trim())
    .filter((part) => part !== '' && part !== '.' && part !== '..')
    .join('/')

/** The folders of a location transfers were saved to, the latest first, each once; not one that's in its trash since. */
export function recentFolders(transfers: readonly Pick<TransferInfo, 'destination' | 'added'>[], name: string, most = 5): string[] {
  const places = [...transfers]
    .sort((a, b) => Date.parse(b.added) - Date.parse(a.added))
    .map((transfer) => placeOf(transfer.destination))
    .filter((place) => place !== null && place.name === name && place.folder !== '' && place.folder.split('/')[0] !== '.naqel-trash')
  return [...new Set(places.map((place) => place!.folder))].slice(0, most)
}
