import { readdirSync, readFileSync } from 'node:fs'
import { join, relative } from 'node:path'
import { describe, expect, it } from 'vitest'

// Buttons are AppButtons, by their role, and dialogs AppDialogs, by their size, so the same role looks the
// same everywhere and their look is written once. Nuxt UI's own are drawn only inside those two.
const src = join(__dirname, '../..')
const allowed: Record<string, RegExp> = {
  'components/common/AppButton.vue': /<UButton\b/,
  'components/common/AppDialog.vue': /<UModal\b/,
}

function files(folder: string): string[] {
  return readdirSync(folder, { withFileTypes: true }).flatMap((entry) =>
    entry.isDirectory() ? files(join(folder, entry.name)) : entry.name.endsWith('.vue') ? [join(folder, entry.name)] : [],
  )
}

describe("the UI's buttons and dialogs", () => {
  it("are AppButtons and AppDialogs, not Nuxt UI's own", () => {
    const found = files(src).flatMap((path) => {
      const name = relative(src, path).replaceAll('\\', '/')
      const text = readFileSync(path, 'utf8')
      return [...text.matchAll(/<(UButton|UModal)\b[^>]*/g)]
        .filter((match) => !allowed[name]?.test(text.slice(match.index)))
        .map((match) => `${name}: ${match[0].replace(/\s+/g, ' ').slice(0, 60)}`)
    })
    expect(found).toEqual([])
  })
})
