import { readdirSync, readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { describe, expect, it } from 'vitest'
import { appLibraries, desktopLibraries, webLibraries } from './about'

const web = join(__dirname, '../..')
const src = join(web, '../..')
/** The projects the app and the server are made of, and the files what's in several is in; not the libraries only plugins use. */
function shippedFiles(): string[] {
  const found = new Set<string>()
  function add(project: string): void {
    if (found.has(project)) return
    found.add(project)
    for (const [, path] of readFileSync(project, 'utf8').matchAll(/<ProjectReference Include="([^"]+)"/g)) add(join(dirname(project), path!.replaceAll('\\', '/')))
  }
  add(join(src, 'Server/Naqel.Server/Naqel.Server.csproj'))
  add(join(src, 'Desktop/Naqel.Desktop/Naqel.Desktop.csproj'))
  const shared = [src, ...readdirSync(src, { withFileTypes: true }).filter((entry) => entry.isDirectory()).map((entry) => join(src, entry.name))]
  return [...found, ...shared.flatMap((folder) => readdirSync(folder).filter((name) => /\.(props|targets)$/.test(name)).map((name) => join(folder, name)))]
}
const listed = (libraries: { packages: string[] }[]) => new Set(libraries.flatMap((library) => library.packages))

describe('the libraries About lists', () => {
  it('are every package the web UI ships, and the icons bundled into it', () => {
    const manifest = JSON.parse(readFileSync(join(web, 'package.json'), 'utf8')) as { dependencies: Record<string, string> }
    const shipped = [...Object.keys(manifest.dependencies), '@iconify-json/lucide']
    expect(shipped.filter((name) => !listed(webLibraries).has(name))).toEqual([])
  })

  it("are every package the app ships, but those only for building, which PrivateAssets keeps out", () => {
    const shipped = shippedFiles().flatMap((path) =>
      [...readFileSync(path, 'utf8').matchAll(/<PackageReference Include="([^"]+)"([^>]*)>/g)]
        .filter((reference) => !/PrivateAssets="all"/i.test(reference[2]!))
        .map((reference) => reference[1]!),
    )
    expect(shipped).toContain('NuGet.Protocol')
    expect(shipped).toContain('Avalonia')
    expect(shipped.filter((name) => !listed([...appLibraries, ...desktopLibraries]).has(name))).toEqual([])
  })
})
