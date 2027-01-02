import { describe, expect, it } from 'vitest'
import { defaultLimit, mostInWorkFolder, transferErrors, transferFields, same, sourceErrors, sourceNameFor, sourceRows, sourcesFrom, withoutPassword, withTransfers, withWorkFolder, workFolderFields, type NaqelSettings, type WorkFolderInfo } from './server-settings'

const settings: NaqelSettings = {
  maxActiveTransfers: 3,
  maxActiveTransfersPerHost: 0,
  connectionsPerTransfer: 4,
  maxBytesPerSecond: 0,
  defaultDestination: null,
  defaultDestinationHasPassword: false,
  rules: [],
  writeMode: 'KeepBoth',
  resolverOrder: [],
  startFollowUps: true,
  checkSavedFiles: false,
  userAgent: null,
  workFolder: null,
  workFolderLimit: null, workFolderUse: null,
  pluginsOffered: true,
  pluginSources: [
    { name: 'feed', address: '/app/feed', enabled: true, hasPassword: false },
    { name: 'nuget.org', address: 'https://api.nuget.org/v3/index.json', enabled: false, hasPassword: false },
  ],
  scheme: 'System',
  language: null,
}

describe("Naqel's settings", () => {
  it('show the speed limit in KB/s, and none as empty', () => {
    expect(transferFields(settings).speedLimit).toBeNull()
    expect(transferFields({ ...settings, maxBytesPerSecond: 2_500_000 }).speedLimit).toBe(2500)
  })

  it('need at least one download and one connection, and a limit that is a whole number', () => {
    const fields = transferFields(settings)
    expect(transferErrors(fields)).toEqual({})
    expect(transferErrors({ ...fields, maxActiveTransfers: 0, connectionsPerTransfer: null, maxActiveTransfersPerHost: 1.5, speedLimit: -1 })).toEqual({
      maxActiveTransfers: 'Enter at least 1.',
      maxActiveTransfersPerHost: 'Enter a whole number, or leave empty for unlimited.',
      connectionsPerTransfer: 'Enter at least 1.',
      speedLimit: 'Enter a whole number, or leave empty for unlimited.',
    })
    expect(transferErrors({ ...fields, maxActiveTransfers: 1.5 }).maxActiveTransfers).toBe('Enter at least 1.')
  })

  it('send the fields with the rest kept as it was', () => {
    const fields = { maxActiveTransfers: 5, maxActiveTransfersPerHost: 2, connectionsPerTransfer: 8, speedLimit: 500, defaultDestination: 'location://films/', writeMode: 'Fail' as const, startFollowUps: false, checkSavedFiles: true, userAgent: 'Mine/1.0' }
    expect(withTransfers(settings, fields)).toEqual({
      ...settings,
      maxActiveTransfers: 5,
      maxActiveTransfersPerHost: 2,
      connectionsPerTransfer: 8,
      maxBytesPerSecond: 500_000,
      defaultDestination: 'location://films/',
      writeMode: 'Fail',
      startFollowUps: false,
      checkSavedFiles: true,
      userAgent: 'Mine/1.0',
    })
    expect(withTransfers(settings, { ...fields, speedLimit: null }).maxBytesPerSecond).toBe(0)
    expect(withTransfers(settings, { ...fields, maxActiveTransfersPerHost: null }).maxActiveTransfersPerHost).toBe(0)
    expect(transferFields(settings).maxActiveTransfersPerHost).toBeNull()
    expect(same(transferFields(withTransfers(settings, fields)), fields)).toBe(true)
  })

  it('edit plugin sources as rows, and keep them trimmed', () => {
    const rows = sourceRows(settings.pluginSources)
    expect(rows).toEqual([
      { name: 'feed', address: '/app/feed', enabled: true },
      { name: 'nuget.org', address: 'https://api.nuget.org/v3/index.json', enabled: false },
    ])
    expect(sourcesFrom([{ name: ' Mine ', address: ' /srv/feed ', enabled: true }])).toEqual([{ name: 'Mine', address: '/srv/feed', enabled: true, hasPassword: false }])
  })

  it('name a plugin source after its address, as the server does', () => {
    expect(sourceNameFor('https://api.nuget.org/v3/index.json')).toBe('nuget.org')
    expect(sourceNameFor('https://nuget.pkg.github.com/me/index.json')).toBe('nuget.pkg.github.com')
    expect(sourceNameFor(' /srv/naqel/packages/ ')).toBe('packages')
    expect(sourceNameFor('C:\\Plugins\\feed')).toBe('feed')
    expect(sourceNameFor('  ')).toBe('')
  })

  it('has no password in an address once it is saved', () => {
    expect(withoutPassword('https://me:secret@feed.test/v3/index.json')).toBe('https://feed.test/v3/index.json')
    expect(withoutPassword('https://feed.test/v3')).toBe('https://feed.test/v3')
    expect(withoutPassword('/srv/me@home/packages')).toBe('/srv/me@home/packages')
  })

  it('need a name and an address for each plugin source, and no address twice', () => {
    const errors = sourceErrors([
      { name: 'One', address: '/srv/feed', enabled: true },
      { name: ' ', address: ' ', enabled: true },
      { name: 'Two', address: '/SRV/feed ', enabled: false },
    ])
    expect(errors[0]).toEqual({})
    expect(Object.keys(errors[1]!)).toEqual(['name', 'address'])
    expect(Object.keys(errors[2]!)).toEqual(['address'])
  })
})

describe('the work folder', () => {
  const info = { startedWith: '/data/work', limitStartedWith: 10_000_000_000 } as WorkFolderInfo

  it('is empty for the one Naqel was started with, whose limit is the one without another', () => {
    const fields = workFolderFields(settings)
    expect(fields).toEqual({ path: '', limit: null, use: null })
    expect(defaultLimit(fields, info)).toBe(10)
    expect(defaultLimit(fields, { ...info, limitStartedWith: null })).toBeNull()
    expect(defaultLimit({ ...fields, path: '/work' }, info)).toBeNull()
    expect(withWorkFolder(settings, { path: ' ', limit: null, use: null })).toEqual(settings)
  })

  it('has its limit in GB, where 0 is none, as something else than not given', () => {
    const changed = withWorkFolder(settings, { path: ' /mnt/work ', limit: 2.5, use: 'WhenThereIsRoom' })
    expect([changed.workFolder, changed.workFolderLimit, changed.workFolderUse]).toEqual(['/mnt/work', 2_500_000_000, 'WhenThereIsRoom'])
    expect(workFolderFields(changed)).toEqual({ path: '/mnt/work', limit: 2.5, use: 'WhenThereIsRoom' })
    expect(withWorkFolder(settings, { path: '', limit: 0, use: null }).workFolderLimit).toBe(0)
  })

  it('can hold its limit at most, or its disk but for what stays free', () => {
    expect(mostInWorkFolder({ limit: 10e9, total: 500e9 })).toBe(10e9)
    expect(mostInWorkFolder({ limit: 10e9, total: 5e9 })).toBe(4.5e9)
    expect(mostInWorkFolder({ limit: null, total: 500e9 })).toBe(498e9)
    expect(mostInWorkFolder({ limit: null, total: null })).toBeNull()
  })
})
