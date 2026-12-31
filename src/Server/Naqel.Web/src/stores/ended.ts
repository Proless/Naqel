import { defineStore } from 'pinia'
import { shallowRef } from 'vue'
import type { TransferInfo } from '../api/client'
import type { NaqelEvent } from '../api/events'

/** How a transfer the user hears about ended. */
export type Ending = 'failed' | 'completed'

/**
 * The transfers that ended, and the user hasn't heard about yet or hasn't dismissed: what the notices say
 * (composables/useEndedNotices.ts), one for those that failed and one for those that completed, however many there are.
 */
export const useEnded = defineStore('ended', () => {
  const failed = shallowRef<TransferInfo[]>([])
  const completed = shallowRef<TransferInfo[]>([])
  const of = { failed, completed }

  const without = (transfers: TransferInfo[], id: string) => (transfers.some((transfer) => transfer.id === id) ? transfers.filter((transfer) => transfer.id !== id) : transfers)

  return {
    failed,
    completed,
    /** Takes an event in: a transfer that ended is news, and one that failed no longer is once it's tried again or removed. */
    take(event: NaqelEvent): void {
      if (event.type !== 'transfer') return
      const { kind, transfer } = event
      if (kind === 'Failed') {
        failed.value = [...without(failed.value, transfer.id), transfer]
      } else if (kind === 'Removed' || transfer.state !== 'Failed') {
        failed.value = without(failed.value, transfer.id)
      }
      if (kind === 'Completed') completed.value = [...without(completed.value, transfer.id), transfer]
    },
    /** Keeps only those that still are failed, where the transfers were listed anew. */
    reset(transfers: TransferInfo[]): void {
      const still = new Set(transfers.filter((transfer) => transfer.state === 'Failed').map((transfer) => transfer.id))
      if (failed.value.some((transfer) => !still.has(transfer.id))) failed.value = failed.value.filter((transfer) => still.has(transfer.id))
    },
    /** The user has heard about those that ended so, or without saying which, needn't hear about any. */
    heard(ending?: Ending): void {
      for (const transfers of ending ? [of[ending]] : [failed, completed]) {
        if (transfers.value.length > 0) transfers.value = []
      }
    },
  }
})
