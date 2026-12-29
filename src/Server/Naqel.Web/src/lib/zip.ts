/**
 * A ZIP file of files with their paths, as they are, without compressing them: for handing a folder over in one request.
 */
export async function zipOf(files: readonly { path: string; file: Blob }[]): Promise<Blob> {
  const names = new TextEncoder()
  const parts: BlobPart[] = []
  const directory: BlobPart[] = []
  let offset = 0
  let directorySize = 0
  for (const { path, file } of files) {
    const name = names.encode(path)
    const crc = crc32(new Uint8Array(await file.arrayBuffer()))
    // What a file's own header and its entry in the directory at the end both say: names in UTF-8, stored, 1 January 1980
    const common = [u16(20), u16(0x0800), u16(0), u16(0), u16(0x21), u32(crc), u32(file.size), u32(file.size), u16(name.length), u16(0)]
    const header = bytes(u32(0x04034b50), ...common)
    parts.push(header, name, file)
    const entry = bytes(u32(0x02014b50), u16(20), ...common, u16(0), u16(0), u16(0), u32(0), u32(offset))
    directory.push(entry, name)
    offset += header.length + name.length + file.size
    directorySize += entry.length + name.length
  }
  const end = bytes(u32(0x06054b50), u16(0), u16(0), u16(files.length), u16(files.length), u32(directorySize), u32(offset), u16(0))
  return new Blob([...parts, ...directory, end], { type: 'application/zip' })
}

const u16 = (value: number) => [value & 0xff, (value >>> 8) & 0xff]
const u32 = (value: number) => [...u16(value), ...u16(value >>> 16)]
const bytes = (...fields: number[][]) => new Uint8Array(fields.flat())

const table = Uint32Array.from({ length: 256 }, (_, n) => {
  for (let bit = 0; bit < 8; bit++) n = n & 1 ? 0xedb88320 ^ (n >>> 1) : n >>> 1
  return n
})

/** The checksum a ZIP file has of each file in it. */
export function crc32(content: Uint8Array): number {
  let crc = 0xffffffff
  for (const byte of content) crc = table[(crc ^ byte) & 0xff]! ^ (crc >>> 8)
  return (crc ^ 0xffffffff) >>> 0
}
