import { t } from '../i18n'
import { jobName } from './format'

/** A name in a folder, as a path; in the location itself for none. */
export const pathIn = (folder: string, name: string) => [folder, name].filter(Boolean).join('/')

/** The folder something is in, empty for the location itself. */
export const folderOf = (path: string) => path.slice(0, Math.max(0, path.lastIndexOf('/')))

// What a file is, by its extension, for its icon
const kinds: Record<string, string> = {
  'i-lucide-file-video': 'avi m2ts m4v mkv mov mp4 mpeg mpg ts webm wmv',
  'i-lucide-file-audio': 'aac flac m4a mp3 ogg opus wav wma',
  'i-lucide-file-image': 'avif bmp gif heic jpeg jpg png svg tif tiff webp',
  'i-lucide-file-archive': '7z bz2 gz iso rar tar tgz xz zip zst',
  'i-lucide-file-text': 'csv doc docx epub md odt pdf rtf txt xls xlsx',
}

/** The icon of something in a location: a folder's, or one for what a file is. */
export function iconOf(item: { name: string; isFolder: boolean }): string {
  if (item.isFolder) return 'i-lucide-folder'
  const extension = item.name.includes('.') ? item.name.split('.').pop()!.toLowerCase() : ''
  return Object.entries(kinds).find(([, extensions]) => extensions.split(' ').includes(extension))?.[0] ?? 'i-lucide-file'
}

/** A file or folder picked to upload or copy: of a storage location, or of the computer the desktop app runs on. */
export interface PickedItem {
  name: string
  /** How a job reads it: location://… or file:… */
  uri: string
  isFolder: boolean
  /** How big it is in bytes, or null for a folder, or where that isn't known. */
  size: number | null
}

/** A link to a folder of a location or of the computer, which is transferred with all that's in it, into one of its name; null for any other. */
export function folderOfLink(link: string): PickedItem | null {
  if (!/^(file|location):/i.test(link) || !link.endsWith('/') || !URL.canParse(link)) return null
  // Not just the location's name
  if (new URL(link).pathname === '/') return null
  return { name: jobName({ reference: link, progress: { files: [] } as never }), uri: link, isFolder: true, size: null }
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
