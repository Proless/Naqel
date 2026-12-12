import type { Complete } from '../api/client'
import { t } from '../i18n'
import type { components } from '../api/schema'

export type NaqelSettings = Complete<components['schemas']['NaqelSettings']>

/** Naqel's settings for transfers as the form edits them: the speed limit in KB/s, none when empty or 0. */
export interface TransferFields {
  maxActiveJobs: number | null
  connectionsPerJob: number | null
  speedLimit: number | null
  defaultDestination: string | null
  /** Whether a finished file another engine takes continues with it, such as a torrent file with BitTorrent. */
  handOverToEngines: boolean
}

export function transferFields(settings: NaqelSettings): TransferFields {
  return {
    maxActiveJobs: settings.maxActiveJobs,
    connectionsPerJob: settings.connectionsPerJob,
    speedLimit: settings.maxBytesPerSecond > 0 ? Math.round(settings.maxBytesPerSecond / 1000) : null,
    defaultDestination: settings.defaultDestination,
    handOverToEngines: settings.handOverToEngines,
  }
}

/** What's wrong with each field, as the desktop checks them: at least one download at once, and one connection. */
export function transferErrors(fields: TransferFields): Partial<Record<keyof TransferFields, string>> {
  const errors: Partial<Record<keyof TransferFields, string>> = {}
  if (!Number.isInteger(fields.maxActiveJobs) || fields.maxActiveJobs! < 1) errors.maxActiveJobs = t('settings.transfers.atLeastOne')
  if (!Number.isInteger(fields.connectionsPerJob) || fields.connectionsPerJob! < 1) errors.connectionsPerJob = t('settings.transfers.atLeastOne')
  if (fields.speedLimit !== null && (!Number.isInteger(fields.speedLimit) || fields.speedLimit < 0)) errors.speedLimit = t('settings.transfers.wholeKBs')
  return errors
}

/** The settings with the fields in them, ready to send. */
export function withTransfers(settings: NaqelSettings, fields: TransferFields): NaqelSettings {
  return {
    ...settings,
    maxActiveJobs: fields.maxActiveJobs ?? settings.maxActiveJobs,
    connectionsPerJob: fields.connectionsPerJob ?? settings.connectionsPerJob,
    maxBytesPerSecond: (fields.speedLimit ?? 0) * 1000,
    defaultDestination: fields.defaultDestination,
    handOverToEngines: fields.handOverToEngines,
  }
}

/** The plugin sources typed, one per line, without blank lines. */
export function sourcesOf(text: string): string[] {
  return text
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => line.length > 0)
}

/** Whether two lists of fields or sources say the same. */
export function same<T>(a: T, b: T): boolean {
  return JSON.stringify(a) === JSON.stringify(b)
}
