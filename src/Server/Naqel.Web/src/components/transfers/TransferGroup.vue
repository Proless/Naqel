<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'
import type { TransferInfo } from '../../api/client'
import { attentionItems, groupLooks, type Group } from '../../lib/groups'
import PageSheet from '../common/PageSheet.vue'
import AlikeRow from './AlikeRow.vue'
import AttentionRow from './AttentionRow.vue'
import GroupTools from './GroupTools.vue'
import TransferLine from './TransferLine.vue'
import TransferRow from './TransferRow.vue'

// A group of the transfers on a sheet: how many, what can be done with all of them, and a row for each of the first, with a
// link to all of them, in a table (TransferTable.vue)
const props = defineProps<{ group: Group; transfers: TransferInfo[]; queued: TransferInfo[]; limit: number }>()
const route = useRoute()
const { t } = useI18n()

// From this many in progress, each has one line
const ROOMY = 5
const items = computed(() => (props.group === 'attention' ? attentionItems(props.transfers) : props.transfers.map((transfer) => ({ key: transfer.id, transfers: [transfer] }))))
const shown = computed(() => items.value.slice(0, props.limit))
const looks = computed(() => groupLooks[props.group])
const roomy = computed(() => props.group === 'in-progress' && props.transfers.length <= ROOMY)
</script>

<template>
  <PageSheet :id="`group-${group}`" :title="t(`transfers.groups.${group}`)" :count="transfers.length" :icon="looks.icon" :tone="looks.tone">
    <template v-if="group !== 'attention'" #actions><GroupTools :group="group" :transfers="transfers" :queued="queued" /></template>
    <TransitionGroup name="row" tag="ul" class="group__list">
      <template v-for="item in shown" :key="item.key">
        <AlikeRow v-if="item.transfers.length > 1" :transfers="item.transfers" />
        <AttentionRow v-else-if="group === 'attention'" :transfer="item.transfers[0]!" />
        <TransferRow v-else-if="roomy" :transfer="item.transfers[0]!" />
        <TransferLine v-else :transfer="item.transfers[0]!" />
      </template>
    </TransitionGroup>
    <footer v-if="shown.length < items.length" class="group__foot">
      <RouterLink :to="{ query: { ...route.query, group } }" class="group__all" :aria-current="undefined">
        {{ t('transfers.group.showAll', { count: transfers.length }) }}<UIcon name="i-lucide-chevron-right" class="group__all-icon rtl:-scale-x-100" aria-hidden="true" />
      </RouterLink>
    </footer>
  </PageSheet>
</template>

<style scoped>
.group__list {
  position: relative;
}
.group__foot {
  padding-inline: var(--space-4);
  border-top: var(--line-thin) solid var(--color-border);
  background: var(--color-surface-strip);
}
.group__all {
  display: inline-flex;
  align-items: center;
  gap: var(--space-1);
  min-height: var(--control-lg);
  border-radius: var(--radius-sm);
  color: var(--color-accent-strong);
  font-weight: var(--weight-semibold);
}
.group__all:hover {
  text-decoration: underline;
  text-underline-offset: var(--underline-offset);
}
.group__all:focus-visible {
  outline: var(--line-medium) solid var(--color-accent);
  outline-offset: var(--focus-offset);
}
.group__all-icon {
  font-size: var(--icon-md);
}
/* A row comes in from the start of the line, and goes at once, as it comes in where it goes */
.row-enter-from {
  opacity: 0;
  transform: translateX(calc(-1 * var(--reveal-offset)));
}
[dir='rtl'] .row-enter-from {
  transform: translateX(var(--reveal-offset));
}
.row-enter-active {
  transition:
    opacity var(--duration-slow) var(--ease-reveal),
    transform var(--duration-slow) var(--ease-reveal);
}
.row-leave-active {
  display: none;
}
.row-move {
  transition: transform var(--duration-base) var(--ease-out);
}
</style>
