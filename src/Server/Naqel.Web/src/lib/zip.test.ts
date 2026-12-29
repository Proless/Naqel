import { describe, expect, it } from 'vitest'
import { crc32, zipOf } from './zip'

describe('a ZIP file', () => {
  it('has the checksum every ZIP program reckons', () => {
    expect(crc32(new TextEncoder().encode('123456789'))).toBe(0xcbf43926)
  })

  it('has each file as it is, at where its directory says', async () => {
    const files = [
      { path: 'plugin.json', file: new Blob(['{}']) },
      { path: 'locales/ünï.json', file: new Blob(['hello']) },
    ]

    const content = new DataView(await (await zipOf(files)).arrayBuffer())
    const text = (from: number, length: number) => new TextDecoder().decode(new Uint8Array(content.buffer, from, length))
    const end = content.byteLength - 22

    expect(content.getUint32(end, true)).toBe(0x06054b50)
    expect(content.getUint16(end + 10, true)).toBe(2)
    let entry = content.getUint32(end + 16, true)
    expect(entry + content.getUint32(end + 12, true)).toBe(end)
    const found: [string, string][] = []
    while (entry < end) {
      expect(content.getUint32(entry, true)).toBe(0x02014b50)
      const [size, nameLength, at] = [content.getUint32(entry + 24, true), content.getUint16(entry + 28, true), content.getUint32(entry + 42, true)]
      expect(content.getUint32(at, true)).toBe(0x04034b50)
      expect(text(at + 30, nameLength)).toBe(text(entry + 46, nameLength))
      found.push([text(entry + 46, nameLength), text(at + 30 + nameLength, size)])
      entry += 46 + nameLength
    }
    expect(found).toEqual([
      ['plugin.json', '{}'],
      ['locales/ünï.json', 'hello'],
    ])
  })
})
