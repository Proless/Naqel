<script setup lang="ts">
import { computed } from 'vue'
import { translatePluginMessage } from '../../i18n/plugins'
import { factTitle, factValue } from '../../lib/facts'
import { blocksOf, type NoticeBlock, type PluginView, type TextBlock } from '../../lib/views'
import ViewItems from './ViewItems.vue'

// A plugin's view's blocks, in order, each drawn as what it is: a text, a notice, facts, items to choose from; the
// fields where the first block of fields is, or last without one, through the slot, as whoever shows the view keeps
// what's typed in them. A block of a kind this UI doesn't know isn't drawn.
// Parts: part-view-blocks, part-view-facts
const props = defineProps<{ view: PluginView | null; pluginId: string | null; chosen: Record<string, string[]> }>()
const emit = defineEmits<{ choose: [key: string, chosen: string[]] }>()
defineSlots<{ fields(): unknown }>()

const blocks = computed(() => blocksOf(props.view))
const firstFields = computed(() => blocks.value.findIndex((block) => block.type === 'fields'))
const textOf = (block: TextBlock) => translatePluginMessage(props.pluginId, block.key, block.text, block.arguments)
const noticeTitle = (block: NoticeBlock) => translatePluginMessage(props.pluginId, block.key && `${block.key}.title`, block.title, block.arguments)
const noticeText = (block: NoticeBlock) =>
  block.text == null ? undefined : translatePluginMessage(props.pluginId, block.key && `${block.key}.text`, block.text, block.arguments)
// Its words in the text's colour, for contrast, its tone in the icon and the sheet
const tones = {
  Info: { color: 'info', icon: 'i-lucide-info', iconClass: 'text-(--color-info)' },
  Warning: { color: 'warning', icon: 'i-lucide-triangle-alert', iconClass: 'text-(--color-warning-icon)' },
  Danger: { color: 'error', icon: 'i-lucide-circle-x', iconClass: 'text-(--color-danger)' },
} as const
</script>

<template>
  <div class="view-blocks part-view-blocks">
    <template v-for="(block, index) in blocks" :key="index">
      <p v-if="block.type === 'text'" class="view-blocks__text" dir="auto">{{ textOf(block) }}</p>
      <UAlert
        v-else-if="block.type === 'notice'"
        :color="tones[block.tone].color"
        variant="subtle"
        :icon="tones[block.tone].icon"
        :title="noticeTitle(block)"
        :description="noticeText(block)"
        :data-notice="block.key ?? undefined"
        :ui="{ title: 'text-(--color-text) font-semibold', description: 'text-(--color-text)', icon: tones[block.tone].iconClass }"
      />
      <dl v-else-if="block.type === 'facts'" class="view-blocks__facts part-view-facts">
        <div v-for="fact in block.facts" :key="fact.key">
          <dt>{{ factTitle(fact, pluginId) }}</dt>
          <dd class="numeric">{{ factValue(fact, pluginId) }}</dd>
        </div>
      </dl>
      <slot v-else-if="block.type === 'fields' && index === firstFields" name="fields" />
      <ViewItems
        v-else-if="block.type === 'items'"
        :block="block"
        :plugin-id="pluginId"
        :chosen="chosen[block.key] ?? []"
        @update:chosen="emit('choose', block.key, $event)"
      />
    </template>
    <slot v-if="firstFields < 0" name="fields" />
  </div>
</template>

<style scoped>
.view-blocks {
  display: flex;
  flex-direction: column;
  gap: var(--space-3);
}
.view-blocks__text {
  font-size: var(--text-sm);
}
.view-blocks__facts {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(var(--fact-min-width), 1fr));
  gap: var(--space-2) var(--space-4);
  font-size: var(--text-xs);
}
.view-blocks__facts dt {
  color: var(--color-text-muted);
}
</style>
