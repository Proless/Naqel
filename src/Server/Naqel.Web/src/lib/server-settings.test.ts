import { describe, expect, it } from 'vitest'
import { transferErrors, transferFields, same, sourceErrors, sourceNameFor, sourceRows, sourcesFrom, withTransfers, type NaqelSettings } from './server-settings'

const settings: NaqelSettings = {
  maxActiveJobs: 3,
  maxActiveJobsPerHost: 0,
  connectionsPerJob: 4,
  maxBytesPerSecond: 0,
  defaultDestination: null,
  rules: [],
  writeMode: 'KeepBoth',
  resolverOrder: [],
  startFollowUps: true,
  checkSavedFiles: false,
  workFolder: null,
  workFolderLimit: null,
  pluginSources: [
    { name: 'feed', address: '/app/feed', enabled: true, builtIn: false },
    { name: 'nuget.org', address: 'https://api.nuget.org/v3/index.json', enabled: false, builtIn: false },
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
    expect(transferErrors({ ...fields, maxActiveJobs: 0, connectionsPerJob: null, maxActiveJobsPerHost: 1.5, speedLimit: -1 })).toEqual({
      maxActiveJobs: 'Enter at least 1.',
      maxActiveJobsPerHost: 'Enter a whole number, or leave empty for unlimited.',
      connectionsPerJob: 'Enter at least 1.',
      speedLimit: 'Enter a whole number, or leave empty for unlimited.',
    })
    expect(transferErrors({ ...fields, maxActiveJobs: 1.5 }).maxActiveJobs).toBe('Enter at least 1.')
  })

  it('send the fields with the rest kept as it was', () => {
    const fields = { maxActiveJobs: 5, maxActiveJobsPerHost: 2, connectionsPerJob: 8, speedLimit: 500, defaultDestination: 'location://films/', writeMode: 'Fail' as const, startFollowUps: false, checkSavedFiles: true }
    expect(withTransfers(settings, fields)).toEqual({
      ...settings,
      maxActiveJobs: 5,
      maxActiveJobsPerHost: 2,
      connectionsPerJob: 8,
      maxBytesPerSecond: 500_000,
      defaultDestination: 'location://films/',
      writeMode: 'Fail',
      startFollowUps: false,
      checkSavedFiles: true,
    })
    expect(withTransfers(settings, { ...fields, speedLimit: null }).maxBytesPerSecond).toBe(0)
    expect(withTransfers(settings, { ...fields, maxActiveJobsPerHost: null }).maxActiveJobsPerHost).toBe(0)
    expect(transferFields(settings).maxActiveJobsPerHost).toBeNull()
    expect(same(transferFields(withTransfers(settings, fields)), fields)).toBe(true)
  })

  it('edit plugin sources as rows, without the one that comes with Naqel, and keep them trimmed', () => {
    const rows = sourceRows([{ name: 'Naqel', address: '/app/plugins', enabled: true, builtIn: true }, ...settings.pluginSources])
    expect(rows).toEqual([
      { name: 'feed', address: '/app/feed', enabled: true },
      { name: 'nuget.org', address: 'https://api.nuget.org/v3/index.json', enabled: false },
    ])
    expect(sourcesFrom([{ name: ' Mine ', address: ' /srv/feed ', enabled: true }])).toEqual([{ name: 'Mine', address: '/srv/feed', enabled: true, builtIn: false }])
  })

  it('name a plugin source after its address, as the server does', () => {
    expect(sourceNameFor('https://api.nuget.org/v3/index.json')).toBe('nuget.org')
    expect(sourceNameFor('https://nuget.pkg.github.com/me/index.json')).toBe('nuget.pkg.github.com')
    expect(sourceNameFor(' /srv/naqel/packages/ ')).toBe('packages')
    expect(sourceNameFor('C:\\Plugins\\feed')).toBe('feed')
    expect(sourceNameFor('  ')).toBe('')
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
