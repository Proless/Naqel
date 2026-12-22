import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { api, type InteractionInfo } from '../api/client'
import type { NaqelEvent } from '../api/events'

/**
 * The questions plugins ask, such as a password for a protected link, oldest first: listed with the transfers, then
 * kept up to date by the events. A job with one waiting needs attention until it's answered or declined.
 */
export const useQuestions = defineStore('questions', () => {
  const waiting = ref<InteractionInfo[]>([])
  const oldest = computed(() => waiting.value[0] ?? null)
  /** The question the user chose to answer, such as from a row's button, before the others. */
  const chosen = ref<string | null>(null)

  return {
    waiting,
    oldest,
    chosen,
    /** Opens a question in the dialog, such as one put aside for later. */
    ask(id: string): void {
      chosen.value = id
    },
    forJob: (jobId: string) => waiting.value.find((question) => question.request.jobId === jobId) ?? null,
    reset(questions: InteractionInfo[]): void {
      waiting.value = questions
    },
    take(event: NaqelEvent): void {
      if (event.type === 'asked' && !waiting.value.some((question) => question.id === event.interaction.id)) {
        waiting.value = [...waiting.value, event.interaction]
      } else if (event.type === 'ended') {
        waiting.value = waiting.value.filter((question) => question.id !== event.interactionId)
      }
    },
    /** Answers a question with one of its buttons and what's typed and chosen in it; null declines it. */
    async answer(id: string, action: string | null, values: Record<string, string> = {}): Promise<void> {
      await api.POST('/api/v1/interactions/{interactionId}/answer', { params: { path: { interactionId: id } }, body: { action, values } })
      waiting.value = waiting.value.filter((question) => question.id !== id)
    },
  }
})
