import { existsSync, readdirSync, readFileSync } from 'node:fs'
import { join, relative } from 'node:path'
import { IntlMessageFormat } from 'intl-messageformat'
import { describe, expect, it } from 'vitest'
import { groups } from '../lib/groups'
import { pluginCategories } from '../lib/plugins'
import { supportedLanguages } from '../i18n'
import en from './en.json'

// The catalogs: every key the UI uses is in English, every English one is used, every message is ICU
// MessageFormat with the same arguments in every language, and the English has none of the words that are never in the UI.
const src = join(__dirname, '..')
const repository = join(src, '../../../..')

// Words that mean nothing to someone using Naqel, always mean something the UI has another word for, or are said the usual
// way instead
const never = [
  'job',
  'jobs',
  'task',
  'tasks',
  'storage location',
  'storage locations',
  'finished',
  'log in',
  'log out',
  'login',
  'add-on',
  'add-ons',
  'marketplace',
  'directory',
  'directories',
  'absolute',
  'contract',
  'contracts',
  'subscribe',
  'question',
  'questions',
  'interaction',
  'interactions',
  'catalog',
  'hand over',
  'handed over',
  'by your rules',
  'as in the settings',
  'used before',
  'not known',
  'found nothing',
  'something at',
  'not answering',
  "doesn't answer",
  'looks like',
  'left out',
  'goes to',
  'as it is',
  'nothing found',
]

type Catalog = { [key: string]: string | Catalog }

function flatten(catalog: Catalog, prefix = ''): Map<string, string> {
  const messages = new Map<string, string>()
  for (const [key, value] of Object.entries(catalog)) {
    const name = prefix ? `${prefix}.${key}` : key
    if (typeof value === 'string') messages.set(name, value)
    else for (const [inner, text] of flatten(value, name)) messages.set(inner, text)
  }
  return messages
}

function sources(folder: string): string[] {
  return readdirSync(folder, { withFileTypes: true }).flatMap((entry) => {
    const path = join(folder, entry.name)
    if (entry.isDirectory()) return entry.name === 'locales' ? [] : sources(path)
    return /\.(vue|ts)$/.test(entry.name) && !/\.(test|d)\.ts$/.test(entry.name) ? [path] : []
  })
}

// The names of a message's arguments, from its syntax tree
function argumentsOf(message: string): string[] {
  const names = new Set<string>()
  const walk = (nodes: unknown[]): void => {
    for (const node of nodes as { value?: unknown; options?: Record<string, { value: unknown[] }>; children?: unknown[] }[]) {
      if (typeof node.value === 'string' && 'type' in node && (node as { type: number }).type !== 0) names.add(node.value)
      for (const option of Object.values(node.options ?? {})) walk(option.value)
      if (node.children) walk(node.children)
    }
  }
  walk(new IntlMessageFormat(message, 'en').getAst())
  return [...names].sort()
}

const english = flatten(en as Catalog)
const code = sources(src).map((path) => ({ path: relative(src, path), text: readFileSync(path, 'utf8') }))
// Keys written out in the code: t('a.b'), t(on ? 'a.on' : 'a.off'), and the routes' titles and groups; any quoted
// name of the catalog's shape counts
const written = new Set(code.flatMap(({ text }) => [...text.matchAll(/'([a-z][a-zA-Z]*(?:\.[a-zA-Z]+)+)'/g)].map((match) => match[1]!)))
// Keys made as the UI runs, t(`states.${state}`): each a pattern, which the keys it matches are used by; one ending in
// what's made, t(`server.${key}`), takes a key of any depth there, as the server's are (ErrorMessagesTests checks them)
const patterns = code.flatMap(({ text }) =>
  [...text.matchAll(/\bt\(\s*`([^`]+)`/g)].map((match) => new RegExp(`^${match[1]!.replace(/\./g, '\\.').replace(/\$\{[^}]+\}$/, '.+').replace(/\$\{[^}]+\}/g, '[^.]+')}$`)),
)
// Of those, the families that must be whole, from what the UI can show: every state, type and unit
const made = new Set([
  ...['Queued', 'Waiting', 'Preparing', 'Checking', 'Transferring', 'Saving', 'AwaitingResponse', 'Paused', 'Finishing', 'Seeding', 'Completed', 'Failed'].map((state) => `states.${state}`),
  ...['download', 'upload', 'copy', 'move'].map((type) => `types.${type}`),
  ...['B', 'KB', 'MB', 'GB', 'TB'].map((unit) => `units.${unit}`),
  ...groups.flatMap((group) => [`transfers.groups.${group}`, `transfers.empty.${group}.title`]),
  ...['pause', 'resume', 'remove', 'copy'].map((what) => `transfers.failed.${what}`),
  ...['Waiting', 'Running', 'Retrying', 'Done', 'Failed'].map((state) => `partStates.${state}`),
  ...['Unknown', 'NotFound', 'AccessDenied', 'Network', 'Timeout', 'Protocol', 'SourceChanged', 'Integrity', 'InsufficientStorage', 'AlreadyExists']
    .concat(['Unsupported', 'Unauthorized', 'RateLimited', 'QuotaExceeded', 'Expired'])
    .map((kind) => `errorKinds.${kind}`),
  ...[...pluginCategories, 'none'].map((category) => `plugins.categories.${category}`),
  ...['continuedAs', 'continues'].map((link) => `transfers.details.${link}`),
  ...['Overwrite', 'KeepBoth', 'Fail'].flatMap((mode) => ['label', 'description'].map((part) => `transfers.writeModes.${mode}.${part}`)),
])

describe('the catalogs', () => {
  it('have every key the UI uses, in English', () => {
    expect([...written, ...made].filter((key) => !english.has(key))).toEqual([])
  })

  it("have no English key the UI doesn't use", () => {
    expect([...english.keys()].filter((key) => !written.has(key) && !made.has(key) && !patterns.some((pattern) => pattern.test(key)))).toEqual([])
  })

  it('are all ICU MessageFormat', () => {
    const broken = [...english].filter(([, message]) => {
      try {
        argumentsOf(message)
        return false
      } catch {
        return true
      }
    })
    expect(broken.map(([key]) => key)).toEqual([])
  })

  it('give every language the same arguments as English', () => {
    const others = readdirSync(__dirname).filter((name) => name.endsWith('.json') && name !== 'en.json')
    for (const name of others) {
      const catalog = flatten(JSON.parse(readFileSync(join(__dirname, name), 'utf8')) as Catalog)
      for (const [key, message] of catalog) {
        expect(english.has(key), `${name}: ${key} isn't in English`).toBe(true)
        expect(argumentsOf(message), `${name}: ${key}`).toEqual(argumentsOf(english.get(key)!))
      }
    }
  })

  it('have every English message in every language Naqel speaks', () => {
    for (const language of supportedLanguages.filter((language) => language !== 'en')) {
      const catalog = flatten(JSON.parse(readFileSync(join(__dirname, `${language}.json`), 'utf8')) as Catalog)
      expect([...english.keys()].filter((key) => !catalog.has(key)), language).toEqual([])
    }
  })

  it("parse as ICU in the plugins that come with Naqel, whose catalogs the server serves", () => {
    const plugins = join(repository, 'src/Plugins')
    const catalogs = readdirSync(plugins, { withFileTypes: true })
      .filter((entry) => entry.isDirectory())
      .flatMap((entry) => {
        const folder = join(plugins, entry.name, 'locales')
        return existsSync(folder) ? readdirSync(folder).map((name) => join(folder, name)) : []
      })
    expect(catalogs.length).toBeGreaterThan(0)
    const broken = catalogs.flatMap((path) =>
      [...flatten(JSON.parse(readFileSync(path, 'utf8')) as Catalog)].flatMap(([key, message]) => {
        try {
          argumentsOf(message)
          return []
        } catch {
          return [`${relative(repository, path)}: ${key}`]
        }
      }),
    )
    expect(broken).toEqual([])
  })

  it("name nothing to fill in where a plugin's settings are worded, which are never given any: a {name} to show is quoted", () => {
    const plugins = join(repository, 'src/Plugins')
    const found = readdirSync(plugins, { withFileTypes: true })
      .filter((entry) => entry.isDirectory() && existsSync(join(plugins, entry.name, 'locales')))
      .flatMap((entry) => readdirSync(join(plugins, entry.name, 'locales')).map((name) => join(plugins, entry.name, 'locales', name)))
      .flatMap((path) =>
        [...flatten(JSON.parse(readFileSync(path, 'utf8')) as Catalog)]
          .filter(([key, message]) => /^(settings|jobSettings|entryKinds|storageKinds)\./.test(key) && argumentsOf(message).length > 0)
          .map(([key]) => `${relative(repository, path)}: ${key}`),
      )
    expect(found).toEqual([])
  })

  it('never write in English what is never in the UI', () => {
    const found = [...english].flatMap(([key, message]) =>
      never.filter((word) => new RegExp(`\\b${word.replace(/[-]/g, '\\-')}\\b`, 'i').test(message)).map((word) => `${key}: ${word}`),
    )
    expect(found).toEqual([])
  })
})
