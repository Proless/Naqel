import { describe, expect, it } from 'vitest'
import { destinationFor, uploadLink } from './files'

describe('picked files and folders', () => {
  it('go into the folder the destination names, a folder into one of its own name there', () => {
    const file = { name: 'report.pdf', uri: 'location://inbox/report.pdf', isFolder: false }
    const folder = { name: 'my photos', uri: 'location://inbox/my%20photos/', isFolder: true }

    expect(destinationFor(file, 'location://backup/')).toBe('location://backup/')
    expect(destinationFor(file, 'https://dav.example.test/files')).toBe('https://dav.example.test/files/')
    expect(destinationFor(folder, 'location://backup/')).toBe('location://backup/my%20photos/')
    expect(destinationFor(folder, 'file:///home/me/Desktop/')).toBe('file:///home/me/Desktop/my%20photos/')
  })

  it('upload to a link that names a server, as a folder', () => {
    expect(uploadLink(' https://dav.example.test/files ')).toEqual({ link: 'https://dav.example.test/files/' })
    expect(uploadLink('sftp://nas/backup/')).toEqual({ link: 'sftp://nas/backup/' })
    expect(uploadLink('')).toEqual({ error: 'Type the link to upload to.' })
    expect(uploadLink('dav.example.test')).toEqual({ error: '"dav.example.test" isn\'t a link.' })
    expect('error' in uploadLink('location://backup/')).toBe(true)
    expect('error' in uploadLink('file:///tmp/')).toBe(true)
  })
})
