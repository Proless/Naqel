import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { api, type PromptInfo } from '../api/client'
import type { NaqelEvent } from '../api/events'
import { translatePluginMessage } from '../i18n/plugins'

/**
 * The open prompts of plugins, such as for a protected link's password, oldest first: listed with the transfers, then
 * kept up to date by the events. A transfer with one awaits the response until the user responds or declines.
 */
export const usePrompts = defineStore('prompts', () => {
  const waiting = ref<PromptInfo[]>([])
  const oldest = computed(() => waiting.value[0] ?? null)
  /** The prompt the user chose to respond to, such as from a row's button, before the others. */
  const chosen = ref<string | null>(null)

  return {
    waiting,
    oldest,
    chosen,
    /** Opens a prompt in the dialog, such as one put aside for later. */
    show(id: string): void {
      chosen.value = id
    },
    /** What a prompt is about, in the words of the plugin it's from, where it has them. */
    titleOf: ({ pluginId, request }: PromptInfo): string => translatePluginMessage(pluginId, `${request.key}.title`, request.title, request.arguments),
    forTransfer: (transferId: string) => waiting.value.find((prompt) => prompt.request.transferId === transferId) ?? null,
    reset(prompts: PromptInfo[]): void {
      waiting.value = prompts
    },
    take(event: NaqelEvent): void {
      if (event.type === 'prompt-opened' && !waiting.value.some((prompt) => prompt.id === event.prompt.id)) {
        waiting.value = [...waiting.value, event.prompt]
      } else if (event.type === 'prompt-closed') {
        waiting.value = waiting.value.filter((prompt) => prompt.id !== event.promptId)
      }
    },
    /** Responds to a prompt with one of its buttons and what's typed and chosen in it; null declines it. */
    async respond(id: string, action: string | null, values: Record<string, string> = {}): Promise<void> {
      await api.POST('/api/v1/prompts/{promptId}/response', { params: { path: { promptId: id } }, body: { action, values } })
      waiting.value = waiting.value.filter((prompt) => prompt.id !== id)
    },
  }
})
