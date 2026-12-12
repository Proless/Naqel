import { describe, expect, it } from 'vitest'
import { transferErrors, transferFields, same, sourcesOf, withTransfers, type NaqelSettings } from './server-settings'

const settings: NaqelSettings = {
  maxActiveJobs: 3,
  connectionsPerJob: 4,
  maxBytesPerSecond: 0,
  defaultDestination: null,
  handOverToEngines: true,
  pluginSources: ['/app/feed', 'https://api.nuget.org/v3/index.json'],
  design: 'kufic',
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
    expect(transferErrors({ ...fields, maxActiveJobs: 0, connectionsPerJob: null, speedLimit: -1 })).toEqual({
      maxActiveJobs: 'At least 1.',
      connectionsPerJob: 'At least 1.',
      speedLimit: 'A whole number of KB/s, or empty for none.',
    })
    expect(transferErrors({ ...fields, maxActiveJobs: 1.5 }).maxActiveJobs).toBe('At least 1.')
  })

  it('send the fields with the rest kept as it was', () => {
    const fields = { maxActiveJobs: 5, connectionsPerJob: 8, speedLimit: 500, defaultDestination: 'location://films/', handOverToEngines: false }
    expect(withTransfers(settings, fields)).toEqual({
      ...settings,
      maxActiveJobs: 5,
      connectionsPerJob: 8,
      maxBytesPerSecond: 500_000,
      defaultDestination: 'location://films/',
      handOverToEngines: false,
    })
    expect(withTransfers(settings, { ...fields, speedLimit: null }).maxBytesPerSecond).toBe(0)
    expect(same(transferFields(withTransfers(settings, fields)), fields)).toBe(true)
  })

  it('take plugin sources one per line, without blank lines', () => {
    expect(sourcesOf(' /app/feed \r\n\nhttps://api.nuget.org/v3/index.json\n  ')).toEqual(['/app/feed', 'https://api.nuget.org/v3/index.json'])
    expect(sourcesOf('')).toEqual([])
  })
})
