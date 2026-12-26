/**
 * A name as part of an address, such as real-debrid for Real-Debrid: its Latin letters, without their accents, and its
 * digits, in lowercase, with hyphens for what's between them; empty where there are none.
 */
export function slugOf(name: string): string {
  return name
    .normalize('NFKD')
    .replace(/\p{Mn}/gu, '')
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-|-$/g, '')
}

/** Each plugin's part of its addresses, by its id: its name, or its id where another has the same name, or none fits an address. */
export function pluginSlugs(plugins: readonly { id: string; name: string }[]): Map<string, string> {
  const names = plugins.map(({ name }) => slugOf(name))
  return new Map(plugins.map(({ id }, i) => [id, names[i] && names.filter((name) => name === names[i]).length === 1 ? names[i]! : slugOf(id)]))
}

/** Where a plugin's settings are: /settings/plugins/<plugin>. */
export const pluginSettingsPath = (plugin: string) => `/settings/plugins/${plugin}`

/** Where a plugin's page is: /pages/<plugin>/<page>. */
export const pluginPagePath = (plugin: string, page: string) => `/pages/${plugin}/${encodeURIComponent(page)}`
