import type { Complete } from '../api/client'
import type { components } from '../api/schema'
import { joinParts, t } from '../i18n'
import { placeOf } from './destinations'
import { typeLooks, typeOf } from './transfers'
import { locationTitle } from './locations'

export type FileType = components['schemas']['FileType']
export type RuleTransferType = components['schemas']['TransferType']
export type DestinationRule = Complete<components['schemas']['DestinationRule']>

/** What a rule can be for, in the order the form offers it. */
export const fileTypes: readonly FileType[] = ['Video', 'Audio', 'Picture', 'Document', 'Archive', 'Program', 'Other']

/** The types of transfer a rule can be for, as a move always says where it goes. */
export const ruleTransferTypes: readonly RuleTransferType[] = ['Download', 'Upload', 'Copy']

/** What a rule's folder can have in braces, for what's known of a transfer, in the order the form offers it. */
export const folderNames = ['type', 'site', 'label', 'channel', 'playlist', 'artist', 'title', 'year', 'month'] as const

/** A rule as the form edits it: its location by the address a choice of one has, and its folder as it's typed. */
export interface RuleDraft {
  sites: string[]
  locations: string[]
  transferTypes: RuleTransferType[]
  types: FileType[]
  labels: string[]
  location: string | undefined
  folder: string
}

export function draftOf(rule: DestinationRule | null, location: string | undefined): RuleDraft {
  if (!rule) return { sites: [], locations: [], transferTypes: [], types: [], labels: [], location, folder: '' }
  const place = placeOf(rule.destination)
  // One into a folder of a location, as the API allows, has it in its folder here
  const folder = [place?.folder, rule.folder].filter(Boolean).join('/')
  return { sites: [...rule.sites], locations: [...rule.locations], transferTypes: [...rule.transferTypes], types: [...rule.types], labels: [...rule.labels], location: place?.location ?? rule.destination, folder }
}

export function ruleFrom(draft: RuleDraft, enabled: boolean): DestinationRule {
  return { destination: draft.location!, folder: draft.folder.trim(), sites: draft.sites, locations: draft.locations, transferTypes: draft.transferTypes, types: draft.types, labels: draft.labels, enabled, hasPassword: false }
}

/** What a rule is for, such as Videos · youtube.com, or every transfer. */
export function ruleSubject(rule: DestinationRule): string {
  const parts = [
    rule.types.map((type) => t(`settings.rules.types.${type}`)).join(', '),
    rule.transferTypes.map((type) => typeLooks[typeOf({ type })].label).join(', '),
    [...rule.sites, ...rule.locations.map((name) => locationTitle(name))].join(', '),
    rule.labels.length > 0 ? t('settings.rules.labelled', { labels: rule.labels.join(', ') }) : '',
  ].filter(Boolean)
  return parts.length > 0 ? joinParts(...parts) : t('settings.rules.everything')
}

/** Where a rule saves to: its location's name and the folder in it, such as media/videos/{channel}. */
export function ruleTarget(rule: DestinationRule): string {
  const place = placeOf(rule.destination)
  return [(place && locationTitle(place.name)) ?? rule.destination.replace(/\/+$/, ''), place?.folder, rule.folder].filter(Boolean).join('/')
}
