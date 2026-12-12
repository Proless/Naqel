import { t } from '../i18n'
/** A file or folder picked to upload or copy: of a storage location, or of the computer the desktop app runs on. */
export interface PickedItem {
  name: string
  /** How a job reads it: location://… or file:… */
  uri: string
  isFolder: boolean
}

/**
 * Where a picked item goes: a file into the folder the destination names, and a folder into a folder of its own name
 * there, as copying a folder does anywhere else, since a job puts a folder's content where it's told.
 */
export function destinationFor(item: PickedItem, to: string): string {
  const folder = to.endsWith('/') ? to : `${to}/`
  return item.isFolder ? `${folder}${encodeURIComponent(item.name)}/` : folder
}

/**
 * A link typed to upload to, as a folder: absolute, not one of this side's own places, ending with a slash. An error
 * says what's wrong with it otherwise.
 */
export function uploadLink(text: string): { link: string } | { error: string } {
  const trimmed = text.trim()
  if (!trimmed) return { error: t('transfers.uploadLink.empty') }
  let url: URL
  try {
    url = new URL(trimmed)
  } catch {
    return { error: t('transfers.uploadLink.notALink', { text: trimmed }) }
  }
  if (url.protocol === 'location:' || url.protocol === 'file:') return { error: t('transfers.uploadLink.notHere') }
  if (!url.hostname) return { error: t('transfers.uploadLink.noServer', { text: trimmed }) }
  return { link: trimmed.endsWith('/') ? trimmed : `${trimmed}/` }
}
