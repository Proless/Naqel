<script setup lang="ts">
import { computed } from 'vue'
import { translatePlugin, translatePluginMessage } from '../../i18n/plugins'
import { factTitle, factValue } from '../../lib/facts'
import { hasSingleContent, type ActionsBlock, type GroupBlock, type NoticeBlock, type Pressed, type TextBlock, type ViewAction, type ViewBlock } from '../../lib/views'
import ViewActions from './ViewActions.vue'
import ViewItems from './ViewItems.vue'
import ViewTable from './ViewTable.vue'

// A plugin's view's blocks (`blocksOf`, those this UI draws), in order, each drawn as what it is: a text, a notice,
// facts, items to choose from, a table, a group under its title, buttons; the fields where the first block of fields
// is, or last without one, through the slot, as whoever shows the view keeps what's typed in them, with the buttons
// that follow them beside them where there's room, as a search's. A block alone in its group, but for texts, goes without
// a title of its own (`alone`), as the group's says what it is; a page's groups are its sections (`sections`). In a page's view (`prefix`, the key its buttons' words are
// under), its buttons and its tables' rows' are pressed (`press`), one at a time (`pressing`); a prompt's buttons are
// its dialog's, which draws its other blocks without any.
const props = withDefaults(
  defineProps<{ blocks: readonly ViewBlock[]; pluginId: string | null; chosen?: Record<string, string[]>; alone?: boolean; sections?: boolean; prefix?: string | null; pressing?: Pressed | null }>(),
  {
    chosen: () => ({}),
    alone: false,
    sections: false,
    prefix: null,
    pressing: null,
  },
)
const emit = defineEmits<{ choose: [key: string, chosen: string[]]; press: [action: ViewAction, rows: string[]] }>()
defineSlots<{ fields(): unknown }>()

const firstFields = computed(() => props.blocks.findIndex((block) => block.type === 'fields'))
// The buttons right after the first fields, which go with them, in a view with buttons
const formActions = computed(() => {
  const next = firstFields.value < 0 ? undefined : props.blocks[firstFields.value + 1]
  return props.prefix !== null && next?.type === 'actions' ? (next as ActionsBlock) : null
})
const groupTitle = (block: GroupBlock) => translatePlugin(props.pluginId, `groups.${block.key}.title`, block.title)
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
  <div class="view-blocks">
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
      <dl v-else-if="block.type === 'facts'" class="view-blocks__facts">
        <div v-for="fact in block.facts" :key="fact.key">
          <dt>{{ factTitle(fact, pluginId) }}</dt>
          <dd>{{ factValue(fact, pluginId) }}</dd>
        </div>
      </dl>
      <div v-else-if="block.type === 'fields' && index === firstFields && formActions" class="view-blocks__form">
        <div class="view-blocks__form-fields"><slot name="fields" /></div>
        <ViewActions :actions="formActions.actions" :plugin-id="pluginId" :prefix="prefix!" :pressing="pressing" @press="emit('press', $event, [])" />
      </div>
      <slot v-else-if="block.type === 'fields' && index === firstFields" name="fields" />
      <ViewActions
        v-else-if="block.type === 'actions' && prefix !== null && !(formActions && index === firstFields + 1)"
        :actions="block.actions"
        :plugin-id="pluginId"
        :prefix="prefix"
        :pressing="pressing"
        @press="emit('press', $event, [])"
      />
      <ViewItems
        v-else-if="block.type === 'items'"
        :block="block"
        :plugin-id="pluginId"
        :chosen="chosen[block.key] ?? []"
        @update:chosen="emit('choose', block.key, $event)"
      />
      <ViewTable
        v-else-if="block.type === 'table'"
        :block="block"
        :plugin-id="pluginId"
        :titled="!alone"
        :prefix="prefix"
        :pressing="pressing"
        @press="(action, rows) => emit('press', action, rows)"
      />
      <section v-else-if="block.type === 'group'" class="view-blocks__group" :class="{ 'view-blocks__group--section': sections }" :data-group="block.key">
        <component :is="sections ? 'h2' : 'h4'" class="view-blocks__heading" :class="{ headline: sections }">{{ groupTitle(block) }}</component>
        <PluginBlocks
          :blocks="block.blocks"
          :plugin-id="pluginId"
          :chosen="chosen"
          :alone="hasSingleContent(block.blocks)"
          :prefix="prefix"
          :pressing="pressing"
          @choose="(key, chosen) => emit('choose', key, chosen)"
          @press="(action, rows) => emit('press', action, rows)"
        />
      </section>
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
.view-blocks__group {
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
}
.view-blocks__heading {
  font-size: var(--text-sm);
  font-weight: var(--weight-semibold);
}
.view-blocks__group--section {
  margin-top: var(--space-3);
}
.view-blocks__group--section .view-blocks__heading {
  font-size: var(--text-lg);
}
/* A form's fields and its buttons beside them, at the foot of the fields, or below them where there's no room */
.view-blocks__form {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  gap: var(--space-3);
}
.view-blocks__form-fields {
  flex: 1 1 var(--view-fields-min-width);
  min-width: 0;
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
.view-blocks__facts > div {
  min-width: 0;
}
.view-blocks__facts dt {
  color: var(--color-text-muted);
}
/* A long value, such as a torrent's info hash, breaks rather than running into the next */
.view-blocks__facts dd {
  overflow-wrap: anywhere;
}
</style>
