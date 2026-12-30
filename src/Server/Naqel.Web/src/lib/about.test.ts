import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import { describe, expect, it } from 'vitest'
import { appLibraries, desktopLibraries, webLibraries } from './about'

const web = join(__dirname, '../..')
const src = join(web, '../..')
/** The project files under a folder, leaving out packages, build output, and the template, whose plugins aren't the app's. */
function projectFiles(folder: string): string[] {
  return readdirSync(folder, { withFileTypes: true }).flatMap((entry) => {
    const path = join(folder, entry.name)
    if (entry.isDirectory()) return ['node_modules', 'bin', 'obj', 'wwwroot', 'Templates'].includes(entry.name) ? [] : projectFiles(path)
    return /\.(csproj|props|targets)$/.test(entry.name) ? [path] : []
  })
}
const listed = (libraries: { packages: string[] }[]) => new Set(libraries.flatMap((library) => library.packages))

describe('the libraries About lists', () => {
  it('are every package the web UI ships, and the icons bundled into it', () => {
    const manifest = JSON.parse(readFileSync(join(web, 'package.json'), 'utf8')) as { dependencies: Record<string, string> }
    const shipped = [...Object.keys(manifest.dependencies), '@iconify-json/lucide']
    expect(shipped.filter((name) => !listed(webLibraries).has(name))).toEqual([])
  })

  it("are every package the app ships, but those only for building, which PrivateAssets keeps out", () => {
    const shipped = projectFiles(src).flatMap((path) =>
      [...readFileSync(path, 'utf8').matchAll(/<PackageReference Include="([^"]+)"([^>]*)>/g)]
        .filter((reference) => !/PrivateAssets="all"/i.test(reference[2]!))
        .map((reference) => reference[1]!),
    )
    expect(shipped.length).toBeGreaterThan(0)
    expect(shipped.filter((name) => !listed([...appLibraries, ...desktopLibraries]).has(name))).toEqual([])
  })
})
