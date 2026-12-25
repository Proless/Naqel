import type { Ref } from 'vue'
import type { NaqelErrorCode } from '../api/client'
import type { Added, NewTransfer } from './jobs'

/** What of New couldn't be added, by its link or its name, and why. */
export interface NotAdded {
  what: string
  error: string
  code?: NaqelErrorCode
}

/** What a tab of New has to add: the transfers, and the resolver chosen for all of them; or why that can't be yet. */
export type ToAdd = { transfers: NewTransfer[]; resolver?: string } | { problem: string }

/** A tab of New, as the dialog around it uses it. */
export interface NewTab {
  /** How many transfers it would add. */
  count: number
  toAdd(): ToAdd
  /** Takes in what became of them: what couldn't be added stays, to change or try again. */
  settle(results: readonly Added[]): void
}

/** The same, as the tab itself exposes it. */
export type ExposedTab = Omit<NewTab, 'count'> & { count: Readonly<Ref<number>> }

/**
 * What of the links couldn't be added, each being one transfer, or one for each of what it holds: a list none of whose transfers
 * was added is named itself, and of any other those that weren't.
 */
export function notAdded(links: readonly { link: string; transfers: readonly NewTransfer[] }[], results: readonly Added[]): NotAdded[] {
  let next = 0
  return links.flatMap(({ link, transfers }) => {
    const failed = transfers.flatMap(({ reference }) => {
      const { error, code } = results[next++]!
      return error ? [{ what: reference, error, code }] : []
    })
    return failed.length > 0 && failed.length === transfers.length ? [{ ...failed[0]!, what: link }] : failed
  })
}
