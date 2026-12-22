<script setup lang="ts">
import { computed } from 'vue'
import { translatePlugin, translatePluginMessage } from '../../i18n/plugins'
import { factTitle, factValue } from '../../lib/facts'
import type { ActionsBlock, GroupBlock, NoticeBlock, TextBlock, ViewAction, ViewBlock } from '../../lib/views'
import ViewActions from './ViewActions.vue'
import ViewItems from './ViewItems.vue'
import ViewTable from './ViewTable.vue'

// A plugin's view's blocks (`blocksOf`, those this UI draws), in order, each drawn as what it is: a text, a notice,
// facts, items to choose from, a table, a group under its title, buttons; the fields where the first block of fields
// is, or last without one, through the slot, as whoever shows the view keeps what's typed in them, with the buttons
// that follow them beside them where there's room, as a search's. A block alone in its group goes without a title of
// its own (`alone`), as the group's says what it is. In a page's view (`prefix`, the key its buttons' words are
// under), its buttons and its tables' rows' are pressed (`press`), one at a time (`pressing`); a question's buttons are
// its dialog's, which draws its other blocks without any.
// Parts: part-view-blocks, part-view-facts, part-view-group, part-view-form
type Pressing = { action: string; row: string | null } | null
const props = withDefaults(
  defineProps<{ blocks: readonly ViewBlock[]; pluginId: string | null; chosen?: Record<string, string[]>; alone?: boolean; prefix?: string | null; pressing?: Pressing }>(),
  {
    chosen: () => ({}),
    alone: false,
    prefix: null,
    pressing: null,
  },
)
const emit = defineEmits<{ choose: [key: string, chosen: string[]]; press: [action: ViewAction, row: string | null] }>()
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
      <div v-else-if="block.type === 'fields' && index === firstFields && formActions" class="view-blocks__form part-view-form">
        <div class="view-blocks__form-fields"><slot name="fields" /></div>
        <ViewActions :actions="formActions.actions" :plugin-id="pluginId" :prefix="prefix!" :pressing="pressing" @press="emit('press', $event, null)" />
      </div>
      <slot v-else-if="block.type === 'fields' && index === firstFields" name="fields" />
      <ViewActions
        v-else-if="block.type === 'actions' && prefix !== null && !(formActions && index === firstFields + 1)"
        :actions="block.actions"
        :plugin-id="pluginId"
        :prefix="prefix"
        :pressing="pressing"
        @press="emit('press', $event, null)"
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
        @press="(action, row) => emit('press', action, row)"
      />
      <section v-else-if="block.type === 'group'" class="view-blocks__group part-view-group" :data-group="block.key">
        <h4 class="view-blocks__heading">{{ groupTitle(block) }}</h4>
        <PluginBlocks
          :blocks="block.blocks"
          :plugin-id="pluginId"
          :chosen="chosen"
          :alone="block.blocks.length === 1"
          :prefix="prefix"
          :pressing="pressing"
          @choose="(key, chosen) => emit('choose', key, chosen)"
          @press="(action, row) => emit('press', action, row)"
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
