import type { Complete } from '../api/client'
import type { components } from '../api/schema'

export type DeviceFiles = Complete<components['schemas']['DeviceFiles']>
export type DeviceRange = Complete<components['schemas']['DeviceRange']>

/** A file, or a folder with all its files, of the device this page is on, dropped on it or chosen. */
export interface DeviceEntry {
  name: string
  isFolder: boolean
  /** How big it is, in bytes, all its files together. */
  size: number
  /** Its files, each with its path from where the entry is, its own name first. */
  files: { path: string; file: File }[]
}

/** Files with their paths, as the entries they're in: those of a folder together, any other by itself. */
export function entriesOf(files: readonly { path: string; file: File }[]): DeviceEntry[] {
  const entries: DeviceEntry[] = []
  const folders = new Map<string, DeviceEntry>()
  for (const each of files) {
    const [name, ...within] = each.path.split('/') as [string, ...string[]]
    let entry = within.length > 0 ? folders.get(name) : undefined
    if (!entry) {
      entry = { name, isFolder: within.length > 0, size: 0, files: [] }
      entries.push(entry)
      if (entry.isFolder) folders.set(name, entry)
    }
    entry.files.push(each)
    entry.size += each.file.size
  }
  return entries
}

/** The entries of files chosen in the browser's own dialog, which says for a folder's where in it they are. */
export const entriesOfFiles = (files: Iterable<File>): DeviceEntry[] => entriesOf([...files].map((file) => ({ path: file.webkitRelativePath || file.name, file })))

/** What was dropped, its folders with all that's in them. What's dropped can only be asked for as it is, so this begins at once. */
export async function entriesDropped(dropped: DataTransfer): Promise<DeviceEntry[]> {
  const items = [...dropped.items].filter((item) => item.kind === 'file').map((item) => ({ entry: item.webkitGetAsEntry(), file: item.getAsFile() }))
  const found = await Promise.all(items.map(async ({ entry, file }) => (entry?.isDirectory ? filesIn(entry as FileSystemDirectoryEntry) : file ? [{ path: file.name, file }] : [])))
  // Each by itself, as two can have the same name
  return found.flatMap(entriesOf)
}

async function filesIn(folder: FileSystemDirectoryEntry): Promise<{ path: string; file: File }[]> {
  const reader = folder.createReader()
  const files: { path: string; file: File }[] = []
  // It answers some at a time, and none once that was all
  for (;;) {
    const some = await new Promise<FileSystemEntry[]>((resolve, reject) => reader.readEntries(resolve, reject))
    if (some.length === 0) return files
    for (const entry of some) {
      if (entry.isDirectory) files.push(...(await filesIn(entry as FileSystemDirectoryEntry)))
      else files.push({ path: entry.fullPath.replace(/^\//, ''), file: await new Promise<File>((resolve, reject) => (entry as FileSystemFileEntry).file(resolve, reject)) })
    }
  }
}

/** Opens the browser's dialog for files of this device, or for a folder; none where it's closed. */
export function pickFiles(folder: boolean, multiple = true): Promise<File[]> {
  return new Promise((resolve) => {
    const input = document.createElement('input')
    input.type = 'file'
    input.multiple = multiple
    input.webkitdirectory = folder
    input.hidden = true
    const done = () => {
      input.remove()
      resolve([...(input.files ?? [])])
    }
    input.addEventListener('change', done)
    input.addEventListener('cancel', done)
    // Some browsers forget one that's nowhere
    document.body.append(input)
    input.click()
  })
}

/** What Naqel is told of an entry's files. */
export const announcementOf = (entry: DeviceEntry) => entry.files.map(({ path, file }) => ({ path, size: file.size, modified: new Date(file.lastModified).toISOString() }))

/** The files of an entry chosen again, in the order they were announced in, or null where they aren't the same, by path, size and date. */
export function sameFiles(announced: DeviceFiles, entry: DeviceEntry | undefined): File[] | null {
  const byPath = new Map(entry?.files.map(({ path, file }) => [path, file]))
  const files = announced.files.map(({ path, size, modified }) => {
    const file = byPath.get(path)
    return file && file.size === size && (!modified || Date.parse(modified) === file.lastModified) ? file : null
  })
  return files.every((file) => file !== null) ? files : null
}

/** What stands for an entry in New until it's added, when it gets its link: the same for the same entry. */
export const placeholderOf = ({ name, isFolder, size, files }: DeviceEntry): string =>
  `device:/${encodeURIComponent(name)}${isFolder ? '/' : ''}#${size}-${files.length}-${files[0]?.file.lastModified ?? 0}`

// A file of a device: in New, or a transfer's, whose link has the id
const link = /^(?:device:\/|location:\/\/device-([0-9a-f]{12})\/)/

/** Whether a link is to a file or folder of the user's device. */
export const isOfDevice = (reference: string): boolean => link.test(reference)

/** The id a transfer's file or folder of the user's device was announced with, or null for any other link. */
export const deviceIdOf = (reference: string): string | null => link.exec(reference)?.[1] ?? null
