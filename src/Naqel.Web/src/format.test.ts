import { describe, expect, it } from 'vitest'
import { bytes, fraction, jobName, rate, remaining, stateText, stateType } from './format'
import type { JobInfo } from './api/client'

const job = (reference: string, names: string[] = []): JobInfo =>
  ({
    reference,
    progress: { files: names.map((name) => ({ name })) },
  }) as unknown as JobInfo

// Numbers follow the user's language, as on the desktop: 1.5 in English, 1,5 in German
const decimal = (value: number) => new Intl.NumberFormat(undefined, { maximumFractionDigits: 1 }).format(value)

describe('format, as the desktop app shows it', () => {
  it("writes sizes in units of 1024 with one decimal at most, in the user's language", () => {
    expect(bytes(0)).toBe('0 B')
    expect(bytes(1023)).toBe('1023 B')
    expect(bytes(1536)).toBe(`${decimal(1.5)} KB`)
    expect(bytes(5 * 1024 * 1024)).toBe('5 MB')
    expect(bytes(3.25 * 1024 ** 4)).toBe(`${decimal(3.3)} TB`)
  })

  it('writes a speed only while something moves', () => {
    expect(rate(0)).toBe('')
    expect(rate(2048.9)).toBe('2 KB/s')
  })

  it('says how long is left only when it can be told', () => {
    expect(remaining(0, null, 100)).toBe('')
    expect(remaining(0, 100, 0)).toBe('')
    expect(remaining(100, 100, 10)).toBe('')
    expect(remaining(0, 10, 100)).toBe('1 s')
    expect(remaining(0, 200, 1)).toBe('3 min 20 s')
    expect(remaining(0, 2 * 3600 + 5 * 60, 1)).toBe('2 h 5 min')
  })

  it('counts the share done only of a known whole', () => {
    expect(fraction(5, null)).toBe(0)
    expect(fraction(5, 0)).toBe(0)
    expect(fraction(5, 10)).toBe(0.5)
    expect(fraction(15, 10)).toBe(1)
  })

  it("names a job after its one file, or else its link's last part", () => {
    expect(jobName(job('https://example.test/a/b.iso', ['b (1).iso']))).toBe('b (1).iso')
    expect(jobName(job('https://example.test/files/my%20file.zip'))).toBe('my file.zip')
    expect(jobName(job('location://downloads/movies/'))).toBe('movies')
    expect(jobName(job('https://example.test/'))).toBe('example.test')
    expect(jobName(job('magnet:?xt=urn:btih:abc'))).toBe('magnet:?xt=urn:btih:abc')
  })

  it('says and colours states by what they mean', () => {
    expect(stateText('NeedsAttention')).toBe('Needs attention')
    expect(stateText('Paused')).toBe('Paused')
    expect(stateType('Seeding')).toBe('success')
    expect(stateType('Failed')).toBe('error')
    expect(stateType('NeedsAttention')).toBe('warning')
    expect(stateType('Queued')).toBe('default')
  })
})
