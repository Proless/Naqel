import { describe, expect, it } from 'vitest'
import { folderOf, iconOf, pathIn, uploadLink } from './files'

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

describe('files', () => {
  it('upload to a link that names a server, as a folder', () => {
    expect(uploadLink(' https://dav.example.test/files ')).toEqual({ link: 'https://dav.example.test/files/' })
    expect(uploadLink('sftp://nas/backup/')).toEqual({ link: 'sftp://nas/backup/' })
    expect(uploadLink('')).toEqual({ error: 'Enter a link.' })
    expect(uploadLink('dav.example.test')).toEqual({ error: '“dav.example.test” isn\'t a valid link.' })
    expect('error' in uploadLink('location://backup/')).toBe(true)
    expect('error' in uploadLink('file:///tmp/')).toBe(true)
  })
})
