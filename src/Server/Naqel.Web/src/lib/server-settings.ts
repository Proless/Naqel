import type { Complete } from '../api/client'
import { t } from '../i18n'
import type { components } from '../api/schema'
import type { WriteMode } from './jobs'

export type NaqelSettings = Complete<components['schemas']['NaqelSettings']>
export type PluginSource = Complete<components['schemas']['PluginSource']>

/** Naqel's settings for transfers as the form edits them: the speed limit in KB/s, and a limit is none when empty or 0. */
export interface TransferFields {
  maxActiveJobs: number | null
  maxActiveJobsPerHost: number | null
  connectionsPerJob: number | null
  speedLimit: number | null
  defaultDestination: string | null
  /** What a new transfer does when a file is there already, unless it says otherwise. */
  writeMode: WriteMode
  /** Whether a finished file another engine takes continues with it, such as a torrent file with BitTorrent. */
  startFollowUps: boolean
  /** Whether what's saved is read back and compared. */
  checkSavedFiles: boolean
}

export function transferFields(settings: NaqelSettings): TransferFields {
  return {
    maxActiveJobs: settings.maxActiveJobs,
    maxActiveJobsPerHost: settings.maxActiveJobsPerHost || null,
    connectionsPerJob: settings.connectionsPerJob,
    speedLimit: settings.maxBytesPerSecond > 0 ? Math.round(settings.maxBytesPerSecond / 1000) : null,
    defaultDestination: settings.defaultDestination,
    writeMode: settings.writeMode,
    startFollowUps: settings.startFollowUps,
    checkSavedFiles: settings.checkSavedFiles,
  }
}

/** What's wrong with each field, as the desktop checks them: at least one download at once, and one connection. */
export function transferErrors(fields: TransferFields): Partial<Record<keyof TransferFields, string>> {
  const errors: Partial<Record<keyof TransferFields, string>> = {}
  if (!Number.isInteger(fields.maxActiveJobs) || fields.maxActiveJobs! < 1) errors.maxActiveJobs = t('settings.transfers.atLeastOne')
  if (!Number.isInteger(fields.connectionsPerJob) || fields.connectionsPerJob! < 1) errors.connectionsPerJob = t('settings.transfers.atLeastOne')
  if (fields.maxActiveJobsPerHost !== null && (!Number.isInteger(fields.maxActiveJobsPerHost) || fields.maxActiveJobsPerHost < 0)) errors.maxActiveJobsPerHost = t('settings.transfers.wholeNumber')
  if (fields.speedLimit !== null && (!Number.isInteger(fields.speedLimit) || fields.speedLimit < 0)) errors.speedLimit = t('settings.transfers.wholeNumber')
  return errors
}

/** The settings with the fields in them, ready to send. */
export function withTransfers(settings: NaqelSettings, fields: TransferFields): NaqelSettings {
  return {
    ...settings,
    maxActiveJobs: fields.maxActiveJobs ?? settings.maxActiveJobs,
    maxActiveJobsPerHost: fields.maxActiveJobsPerHost ?? 0,
    connectionsPerJob: fields.connectionsPerJob ?? settings.connectionsPerJob,
    maxBytesPerSecond: (fields.speedLimit ?? 0) * 1000,
    defaultDestination: fields.defaultDestination,
    writeMode: fields.writeMode,
    startFollowUps: fields.startFollowUps,
    checkSavedFiles: fields.checkSavedFiles,
  }
}

/** A plugin source as the form edits it. */
export interface SourceRow {
  name: string
  address: string
  enabled: boolean
}

export function sourceRows(sources: readonly PluginSource[]): SourceRow[] {
  return sources.filter((source) => !source.builtIn).map((source) => ({ name: source.name, address: source.address, enabled: source.enabled }))
}

/**
 * A name for a source at an address, as the server names those it's configured with: a feed after its host, without
 * an api. in front (nuget.org), a folder after its own name; empty for nothing typed.
 */
export function sourceNameFor(address: string): string {
  const typed = address.trim()
  if (!typed) return ''
  try {
    const url = new URL(typed)
    if (url.protocol === 'http:' || url.protocol === 'https:') return url.hostname.replace(/^api\./i, '')
  } catch {
    // Not a link: a folder
  }
  return typed.replace(/[\\/]+$/, '').split(/[\\/]/).pop() || typed
}

/** What's wrong with each row, as the server checks them: a name and an address each, and no address twice. */
export function sourceErrors(rows: readonly SourceRow[]): { name?: string; address?: string }[] {
  return rows.map((row, index) => {
    const errors: { name?: string; address?: string } = {}
    if (!row.name.trim()) errors.name = t('plugins.sources.needsName')
    const address = row.address.trim().toLowerCase()
    if (!address) errors.address = t('plugins.sources.needsAddress')
    else if (rows.some((other, at) => at < index && other.address.trim().toLowerCase() === address)) errors.address = t('plugins.sources.twice')
    return errors
  })
}

/** The rows as the settings keep them. */
export function sourcesFrom(rows: readonly SourceRow[]): PluginSource[] {
  return rows.map((row) => ({ name: row.name.trim(), address: row.address.trim(), enabled: row.enabled, builtIn: false }))
}

/** Whether two lists of fields or sources say the same. */
export function same<T>(a: T, b: T): boolean {
  return JSON.stringify(a) === JSON.stringify(b)
}
