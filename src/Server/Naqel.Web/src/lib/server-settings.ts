import type { Complete } from '../api/client'
import { t } from '../i18n'
import type { components } from '../api/schema'
import type { WriteMode } from './transfers'

export type NaqelSettings = Complete<components['schemas']['NaqelSettings']>
export type PluginSource = Complete<components['schemas']['PluginSource']>

/** Naqel's settings for transfers as the form edits them: the speed limit in KB/s, and a limit is none when empty or 0. */
export interface TransferFields {
  maxActiveTransfers: number | null
  maxActiveTransfersPerHost: number | null
  connectionsPerTransfer: number | null
  speedLimit: number | null
  defaultDestination: string | null
  /** What a new transfer does when a file is there already, unless it says otherwise. */
  writeMode: WriteMode
  /** Whether a finished file another engine takes continues with it, such as a torrent file with BitTorrent. */
  startFollowUps: boolean
  /** Whether what's saved is read back and compared. */
  checkSavedFiles: boolean
  /** What Naqel sends sites as its User-Agent, empty for its own. */
  userAgent: string
}

export function transferFields(settings: NaqelSettings): TransferFields {
  return {
    maxActiveTransfers: settings.maxActiveTransfers,
    maxActiveTransfersPerHost: settings.maxActiveTransfersPerHost || null,
    connectionsPerTransfer: settings.connectionsPerTransfer,
    speedLimit: settings.maxBytesPerSecond > 0 ? Math.round(settings.maxBytesPerSecond / 1000) : null,
    defaultDestination: settings.defaultDestination,
    writeMode: settings.writeMode,
    startFollowUps: settings.startFollowUps,
    checkSavedFiles: settings.checkSavedFiles,
    userAgent: settings.userAgent ?? '',
  }
}

/** What's wrong with each field, as the desktop checks them: at least one download at once, and one connection. */
export function transferErrors(fields: TransferFields): Partial<Record<keyof TransferFields, string>> {
  const errors: Partial<Record<keyof TransferFields, string>> = {}
  if (!Number.isInteger(fields.maxActiveTransfers) || fields.maxActiveTransfers! < 1) errors.maxActiveTransfers = t('settings.transfers.atLeastOne')
  if (!Number.isInteger(fields.connectionsPerTransfer) || fields.connectionsPerTransfer! < 1) errors.connectionsPerTransfer = t('settings.transfers.atLeastOne')
  if (fields.maxActiveTransfersPerHost !== null && (!Number.isInteger(fields.maxActiveTransfersPerHost) || fields.maxActiveTransfersPerHost < 0)) errors.maxActiveTransfersPerHost = t('settings.transfers.wholeNumber')
  if (fields.speedLimit !== null && (!Number.isInteger(fields.speedLimit) || fields.speedLimit < 0)) errors.speedLimit = t('settings.transfers.wholeNumber')
  return errors
}

/** The settings with the fields in them, ready to send. */
export function withTransfers(settings: NaqelSettings, fields: TransferFields): NaqelSettings {
  return {
    ...settings,
    maxActiveTransfers: fields.maxActiveTransfers ?? settings.maxActiveTransfers,
    maxActiveTransfersPerHost: fields.maxActiveTransfersPerHost ?? 0,
    connectionsPerTransfer: fields.connectionsPerTransfer ?? settings.connectionsPerTransfer,
    maxBytesPerSecond: (fields.speedLimit ?? 0) * 1000,
    defaultDestination: fields.defaultDestination,
    writeMode: fields.writeMode,
    startFollowUps: fields.startFollowUps,
    checkSavedFiles: fields.checkSavedFiles,
    userAgent: fields.userAgent.trim() || null,
  }
}

export type WorkFolderUse = components['schemas']['WorkFolderUse']
export type WorkFolderInfo = Complete<components['schemas']['WorkFolderInfo']>

/** The work folder as the form edits it: its path, empty for the one Naqel was started with, its limit in GB, and when it's used, both `null` for none given. */
export interface WorkFolderFields {
  path: string
  limit: number | null
  use: WorkFolderUse | null
}

const GB = 1_000_000_000

export function workFolderFields(settings: NaqelSettings): WorkFolderFields {
  return { path: settings.workFolder ?? '', limit: settings.workFolderLimit === null ? null : settings.workFolderLimit / GB, use: settings.workFolderUse }
}

/** The most the folder typed may hold while no limit is given, in GB, or null for no limit: that of the one Naqel was started with, or none in another. */
export function defaultLimit(fields: WorkFolderFields, info: WorkFolderInfo): number | null {
  return fields.path.trim() || !info.limitStartedWith ? null : info.limitStartedWith / GB
}

/** The most a transfer can ever have in the work folder: its limit, or all of its disk but what always stays free; null where neither is known. */
export function mostInWorkFolder({ limit, total }: Pick<WorkFolderInfo, 'limit' | 'total'>): number | null {
  const ofDisk = total ? total - Math.min(2 * GB, total / 10) : null
  return limit && ofDisk ? Math.min(limit, ofDisk) : limit || ofDisk
}

/** The settings with the work folder in them, ready to send. */
export function withWorkFolder(settings: NaqelSettings, fields: WorkFolderFields): NaqelSettings {
  return { ...settings, workFolder: fields.path.trim() || null, workFolderLimit: fields.limit === null ? null : Math.round(fields.limit * GB), workFolderUse: fields.use }
}

/** A plugin source as the form edits it. */
export interface SourceRow {
  name: string
  address: string
  enabled: boolean
}

export function sourceRows(sources: readonly PluginSource[]): SourceRow[] {
  return sources.map((source) => ({ name: source.name, address: source.address, enabled: source.enabled }))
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

/** An address without the user name and password in it, as the server gives it out once it's saved. */
export function withoutPassword(address: string): string {
  if (!URL.canParse(address)) return address
  const url = new URL(address)
  if (!url.username && !url.password) return address
  url.username = ''
  url.password = ''
  return url.href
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
  return rows.map((row) => ({ name: row.name.trim(), address: row.address.trim(), enabled: row.enabled, hasPassword: false }))
}

/** Whether two lists of fields or sources say the same. */
export function same<T>(a: T, b: T): boolean {
  return JSON.stringify(a) === JSON.stringify(b)
}
