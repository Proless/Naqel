<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { translatePlugin } from '../../i18n/plugins'
import { joinParts } from '../../i18n'
import { factValue } from '../../lib/facts'
import { bytes } from '../../lib/format'
import { chosenSize, chosenState, choose, leavesOf, type ItemsBlock, type ViewItem } from '../../lib/views'

// A plugin's items to choose from, such as a torrent's files or a playlist's videos: a list, or a tree whose folders
// open and close, each with a box that chooses it and all it holds; how many are chosen and how big, and all or none.
// Parts: part-view-items, part-view-items-head, part-view-items-list
const props = defineProps<{ block: ItemsBlock; pluginId: string | null; chosen: string[] }>()
const emit = defineEmits<{ 'update:chosen': [string[]] }>()
const { t } = useI18n()

const title = computed(() => translatePlugin(props.pluginId, `jobSettings.${props.block.key}.title`, props.block.title))
const leaves = computed(() => leavesOf(props.block.items))
const set = computed(() => new Set(props.chosen))
const size = computed(() => chosenSize(props.block, props.chosen))
const summary = computed(() => {
  const chosen = t('views.items.chosen', { chosen: props.chosen.length, count: leaves.value.length })
  return size.value === null ? chosen : `${chosen} · ${bytes(size.value)}`
})
// A long tree starts closed, but for its first level
const many = computed(() => leaves.value.length > 50)
const shut = ref(new Set<string>())
const opened = ref(new Set<string>())
const isOpen = (item: ViewItem) => (many.value ? opened.value.has(item.id) : !shut.value.has(item.id))
function flip(item: ViewItem): void {
  const which = many.value ? opened : shut
  const next = new Set(which.value)
  if (next.has(item.id)) next.delete(item.id)
  else next.add(item.id)
  which.value = next
}

// The items as rows, each at its depth, those in a closed folder left out
const rows = computed(() => {
  const all: { item: ViewItem; depth: number }[] = []
  const walk = (items: readonly ViewItem[], depth: number) =>
    items.forEach((item) => {
      all.push({ item, depth })
      if (item.children.length > 0 && isOpen(item)) walk(item.children, depth + 1)
    })
  walk(props.block.items, 0)
  return all
})
const nested = computed(() => props.block.items.some((item) => item.children.length > 0))

const setAll = (on: boolean) => emit('update:chosen', on ? leaves.value.map((item) => item.id) : [])
const toggle = (item: ViewItem, on: boolean) => emit('update:chosen', choose(props.block, props.chosen, item, on))
// Its facts' values only, such as a file's size, as the block's title says what they are
const factsOf = (item: ViewItem) => joinParts(...item.facts.slice(0, 2).map((fact) => factValue(fact, props.pluginId)))
</script>

<template>
  <section class="view-items part-view-items" :aria-label="title" :data-items="block.key">
    <header class="view-items__head part-view-items-head">
      <div class="view-items__what">
        <p class="view-items__title">{{ title }}</p>
        <p class="view-items__summary" role="status">{{ summary }}</p>
      </div>
      <AppButton kind="quiet" size="xs" :disabled="chosen.length === leaves.length" @click="setAll(true)">{{ t('views.items.all') }}</AppButton>
      <AppButton kind="quiet" size="xs" :disabled="chosen.length === 0" @click="setAll(false)">{{ t('views.items.none') }}</AppButton>
    </header>
    <ul class="view-items__list part-view-items-list">
      <li v-for="{ item, depth } in rows" :key="item.id" class="view-items__row" :style="{ '--depth': depth }" :data-item="item.id">
        <AppButton
          v-if="item.children.length > 0"
          kind="quiet"
          size="xs"
          square
          :icon="isOpen(item) ? 'i-lucide-chevron-down' : 'i-lucide-chevron-right'"
          class="view-items__flip rtl:[&_svg]:-scale-x-100"
          :aria-expanded="isOpen(item)"
          :aria-label="isOpen(item) ? t('views.items.close', { name: item.title }) : t('views.items.open', { name: item.title })"
          @click="flip(item)"
        />
        <span v-else-if="nested" class="view-items__flip" aria-hidden="true" />
        <UCheckbox
          :model-value="chosenState(item, set)"
          class="view-items__check"
          :ui="{ label: 'view-items__name' }"
          :label="item.title"
          @update:model-value="(value) => toggle(item, value === true)"
        />
        <span v-if="item.facts.length > 0" class="view-items__facts numeric">{{ factsOf(item) }}</span>
      </li>
    </ul>
  </section>
</template>

<style scoped>
.view-items {
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
}
.view-items__head {
  display: flex;
  align-items: center;
  gap: var(--space-2);
}
.view-items__what {
  flex: 1;
  min-width: 0;
}
.view-items__title {
  font-weight: var(--weight-medium);
  font-size: var(--text-sm);
}
.view-items__summary {
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
.view-items__list {
  max-height: var(--picker-height);
  overflow-y: auto;
  border: var(--line-thin) solid var(--color-border);
  border-radius: var(--radius-sm);
  padding-block: var(--space-1);
}
.view-items__row {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  padding-block: var(--space-1);
  padding-inline: calc(var(--space-2) + var(--depth) * var(--space-5)) var(--space-2);
  font-size: var(--text-sm);
}
.view-items__flip {
  flex: none;
  width: var(--space-6);
}
.view-items__check {
  flex: 1;
  min-width: 0;
}
.view-items__check :deep(.view-items__name) {
  overflow-wrap: anywhere;
}
.view-items__facts {
  flex: none;
  color: var(--color-text-muted);
  font-size: var(--text-xs);
}
</style>
