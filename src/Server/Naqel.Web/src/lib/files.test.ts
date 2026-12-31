import { describe, expect, it } from 'vitest'
import type { TransferInfo } from '../api/client'
import { folderOfLink, folderOf, iconOf, pathIn, seedingAmong, transfersInto, uploadLink, usingAmong, whyNotInto } from './files'

describe('paths in a location', () => {
  it('are put together and taken apart', () => {
    expect(pathIn('', 'a.txt')).toBe('a.txt')
    expect(pathIn('films/2026', 'a.txt')).toBe('films/2026/a.txt')
    expect(folderOf('films/2026/a.txt')).toBe('films/2026')
    expect(folderOf('a.txt')).toBe('')
  })

  it('have an icon for what they are', () => {
    expect(iconOf({ name: 'films.zip', isFolder: true })).toBe('i-lucide-folder')
    expect(iconOf({ name: 'My film.MKV', isFolder: false })).toBe('i-lucide-file-video')
    expect(iconOf({ name: 'zip', isFolder: false })).toBe('i-lucide-file')
  })
})

describe('what is copied or moved out of a folder', () => {
  const item = (path: string, isFolder = false) => ({ path, isFolder, name: path.split('/').pop()!, uri: `location://nas/${path}${isFolder ? '/' : ''}` })
  const films = item('films', true)
  const note = item('films/note.txt')

  it('goes anywhere but into itself, and is moved to another folder only', () => {
    const why = (them: ReturnType<typeof item>, folder: string, move: boolean, location = 'nas') => whyNotInto([them], 'nas', { location, folder }, move)
    expect(why(films, 'films', false)).toBe("films can't be copied into itself")
    expect(why(films, 'films/2026', true)).toBe("films can't be moved into itself")
    expect(why(films, 'films 2', true)).toBeNull()
    expect(why(films, 'films', true, 'backup')).toBeNull()
    expect(why(note, 'films', true)).toBe('note.txt is already in this folder')
    expect(why(note, 'films', false)).toBeNull()
    expect(why(note, '', true)).toBeNull()
  })

  it('is a transfer each, a folder into one of its name, numbered where it is copied beside itself', () => {
    expect(transfersInto([films, note], 'nas', { location: 'backup', folder: 'my files' }, true, [])).toEqual([
      { reference: 'location://nas/films/', destination: 'location://backup/my%20files/', folder: 'films', resolver: 'naqel', move: true },
      { reference: 'location://nas/films/note.txt', destination: 'location://backup/my%20files/', folder: undefined, resolver: 'naqel', move: true },
    ])
    const beside = (location: string) => transfersInto([films], 'nas', { location, folder: '' }, false, [{ name: 'films' }, { name: 'Films (1)' }])[0]!.folder
    expect(beside('nas')).toBe('films (2)')
    expect(beside('backup')).toBe('films')
  })

  it('may have a file of a transfer that seeds', () => {
    const transfer = (id: string, state: string, destination: string, ...paths: string[]) => ({ id, state, destination, progress: { files: paths.map((path) => ({ path, name: 'one.iso' })) } }) as unknown as TransferInfo
    const transfers = [transfer('a', 'Completed', 'location://nas/films/', 'album/1.mkv'), transfer('b', 'Seeding', 'location://backup/films/', 'album/1.mkv'), transfer('c', 'Seeding', 'location://nas/films/', 'album/1.mkv'), transfer('d', 'Seeding', 'location://nas/', '')]
    const among = (...them: ReturnType<typeof item>[]) => seedingAmong(transfers, 'nas', them)?.id
    expect(among(films)).toBe('c')
    expect(among(item('films/album/1.mkv'))).toBe('c')
    expect(among(item('one.iso'))).toBe('d')
    expect(among(note, item('films/alb', true))).toBeUndefined()
  })

  it('may be used by a transfer that is not completed', () => {
    const using = (them: ReturnType<typeof item>, transfer: { state?: string; reference?: string; destination?: string; completed?: string; contentComplete?: boolean; file?: object }) => {
      const { file, contentComplete, ...rest } = transfer
      const all = [{ state: 'Transferring', reference: 'https://example.test/', destination: 'location://nas/', ...rest, progress: { contentComplete, files: file ? [file] : [] } }]
      return usingAmong(all as unknown as TransferInfo[], 'nas', [them]) !== null
    }
    const saving = { destination: 'location://nas/films/2026/' }
    for (const state of ['Transferring', 'Queued', 'Paused', 'Failed']) expect(using(films, { ...saving, state })).toBe(true)
    // Those completed follow their files, also one that waits to seed again or whose seeding is paused
    for (const done of [{ state: 'Completed' }, { state: 'Seeding' }, { state: 'Queued', completed: '2026-12-27T10:00:00Z' }, { state: 'Paused', contentComplete: true }]) expect(using(films, { ...saving, ...done })).toBe(false)
    expect(using(note, saving)).toBe(false)
    expect(using(films, { destination: 'location://backup/films/' })).toBe(false)
    // What it reads: the item, something in it, or a folder it's in
    for (const reference of ['location://nas/films/', 'location://nas/films/note.txt', 'location://nas/']) expect(using(films, { reference, destination: 'location://backup/' })).toBe(true)
    expect(using(note, { reference: 'location://nas/films/', destination: 'location://backup/' })).toBe(true)
    expect(using(note, { reference: 'location://nas/films/other.txt', destination: 'location://backup/' })).toBe(false)
    // What it saved, under the name that got, not one it's still to save or that another file had already
    const saved = (file: object) => using(note, { destination: 'location://nas/films/', file: { path: '', name: 'note.txt', ...file } })
    for (const location of ['/srv/nas/films/note.txt', 'C:\\nas\\films\\note.txt', 'location://nas/films/note.txt', 'films/note.txt']) expect(saved({ done: true, location })).toBe(true)
    expect(saved({ done: false, location: null })).toBe(false)
    expect(saved({ done: true, location: '/srv/nas/films/note (1).txt' })).toBe(false)
  })
})

describe('files', () => {
  it('are a folder where a link to a location or the computer ends with a slash, called as it is', () => {
    expect(folderOfLink('file:///home/sam/My%20trip/')).toEqual({ name: 'My trip', uri: 'file:///home/sam/My%20trip/', isFolder: true, size: null })
    expect(folderOfLink('location://device-0123456789ab/Trip/')?.name).toBe('Trip')
    for (const other of ['file:///home/sam/a.txt', 'location://nas/', 'https://example.test/files/']) expect(folderOfLink(other)).toBeNull()
  })

  it('upload to a link that names a server, as a folder', () => {
    expect(uploadLink(' https://dav.example.test/files ')).toEqual({ link: 'https://dav.example.test/files/' })
    expect(uploadLink('sftp://nas/backup/')).toEqual({ link: 'sftp://nas/backup/' })
    expect(uploadLink('')).toEqual({ error: 'Enter a link.' })
    expect(uploadLink('dav.example.test')).toEqual({ error: '“dav.example.test” isn\'t a valid link.' })
    expect('error' in uploadLink('location://backup/')).toBe(true)
    expect('error' in uploadLink('file:///tmp/')).toBe(true)
  })
})
