<script setup lang="ts">
import { computed, ref, useTemplateRef } from 'vue'
import { useI18n } from 'vue-i18n'
import type { TransferInfo } from '../../api/client'
import { useRowsInView } from '../../composables/useRowsInView'
import { useSelection } from '../../composables/useSelection'
import { useTransferActions } from '../../composables/useTransferActions'
import { canContinue, canPause } from '../../lib/actions'
import { groupLooks, type Group } from '../../lib/groups'
import PageSheet from '../common/PageSheet.vue'
import GroupTools from './GroupTools.vue'
import TransferTableRow from './TransferTableRow.vue'

// All transfers of one group in a table, thousands too, as it draws only the rows in view; with some selected, what can be
// done with them takes the place of the group's heading, and stays in sight while the page scrolls
const props = defineProps<{ group: Group; transfers: TransferInfo[]; queued: TransferInfo[] }>()
const actions = useTransferActions()
const { t } = useI18n()

const looks = computed(() => groupLooks[props.group])
const title = computed(() => t(`transfers.groups.${props.group}`))

const body = useTemplateRef<HTMLElement>('body')
const rows = useRowsInView(body, () => props.transfers.length)
const drawn = computed(() => props.transfers.slice(rows.value.start, rows.value.end))

const { selected, all, toggle, selectAll, clear } = useSelection(() => props.transfers.map((transfer) => transfer.id))
const chosen = computed(() => props.transfers.filter((transfer) => selected.value.has(transfer.id)))
const pausable = computed(() => chosen.value.filter((transfer) => canPause(transfer.state)))
const continuable = computed(() => chosen.value.filter(canContinue))
// What fails or waits is tried again, what's paused goes on
const again = computed(() => (continuable.value.every((transfer) => transfer.state !== 'Paused') ? 'retry' : 'resume'))

// Until the answer, as thousands take a moment
const busy = ref(false)
async function run(task: () => Promise<void>): Promise<void> {
  busy.value = true
  await task()
  busy.value = false
}
</script>

<template>
  <PageSheet
    :id="`group-${group}`"
    :title="chosen.length === 0 ? title : undefined"
    :label="title"
    :count="transfers.length"
    :icon="looks.icon"
    :tone="looks.tone"
    :class="{ 'sheet--selecting': chosen.length > 0 }"
  >
    <template v-if="group !== 'attention'" #actions><GroupTools :group="group" :transfers="transfers" :queued="queued" /></template>
    <div v-if="chosen.length > 0" class="selection" role="group" :aria-label="t('transfers.table.selected', { count: chosen.length })" data-testid="selection">
      <span class="selection__count" aria-live="polite">{{ t('transfers.table.selected', { count: chosen.length }) }}</span>
      <AppButton v-if="pausable.length > 0" kind="secondary" icon="i-lucide-pause" :disabled="busy" @click="run(() => actions.pause(pausable))">{{ t('transfers.row.pause') }}</AppButton>
      <AppButton v-if="continuable.length > 0" kind="secondary" :icon="again === 'retry' ? 'i-lucide-rotate-cw' : 'i-lucide-play'" :disabled="busy" @click="run(() => actions.resume(continuable))">
        {{ t(`transfers.row.${again}`) }}
      </AppButton>
      <AppButton kind="secondary" icon="i-lucide-trash-2" :disabled="busy" @click="actions.askRemove(chosen)">{{ t('transfers.remove.remove') }}</AppButton>
      <span class="selection__rest">
        <AppButton v-if="all !== true" kind="accent-link" @click="selectAll">{{ t('transfers.table.selectAll', { count: transfers.length }) }}</AppButton>
        <AppButton kind="link" @click="clear">{{ t('transfers.table.clear') }}</AppButton>
      </span>
    </div>
    <table class="table" :class="`table--${group}`" :aria-label="title" :aria-rowcount="transfers.length + 1">
      <thead class="head">
        <tr aria-rowindex="1">
          <th class="cell cell--select"><UCheckbox :model-value="all" :aria-label="t('transfers.table.selectAll', { count: transfers.length })" @update:model-value="all === true ? clear() : selectAll()" /></th>
          <th scope="col" class="cell cell--name">{{ t('transfers.table.name') }}</th>
          <th scope="col" class="cell cell--type">{{ t('transfers.table.type') }}</th>
          <th scope="col" class="cell cell--from">{{ t('transfers.table.from') }}</th>
          <th scope="col" class="cell cell--to">{{ t('transfers.table.to') }}</th>
          <th scope="col" class="cell cell--state">{{ group === 'attention' ? t('transfers.table.reason') : t('transfers.table.state') }}</th>
          <th scope="col" class="cell cell--size">{{ t('transfers.table.size') }}</th>
          <th scope="col" class="cell cell--actions"><span class="sr-only">{{ t('transfers.table.actions') }}</span></th>
        </tr>
      </thead>
      <tbody ref="body">
        <!-- In one column, as spanning those a narrow table hides would add them back -->
        <tr v-if="rows.before > 0" aria-hidden="true"><td class="space" :style="{ height: `${rows.before}px` }" /></tr>
        <TransferTableRow
          v-for="(transfer, index) in drawn"
          :key="transfer.id"
          :transfer="transfer"
          :selected="selected.has(transfer.id)"
          :aria-rowindex="rows.start + index + 2"
          @select="(range) => toggle(transfer.id, range)"
        />
        <tr v-if="rows.after > 0" aria-hidden="true"><td class="space" :style="{ height: `${rows.after}px` }" /></tr>
      </tbody>
    </table>
  </PageSheet>
</template>

<style scoped>
.selection {
  position: sticky;
  inset-block-start: 0;
  z-index: var(--z-sticky);
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2);
  min-height: var(--strip-height);
  padding: var(--space-2) var(--space-4);
  border-bottom: var(--line-thin) solid var(--color-border);
  background: var(--color-accent-strip);
}
.selection__count {
  margin-inline-end: var(--space-2);
  font-weight: var(--weight-semibold);
}
.selection__rest {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  margin-inline-start: auto;
}
.table {
  width: 100%;
  border-collapse: separate;
  border-spacing: 0;
  /* The columns are as wide as they say, whatever's in them, so they stay as they are while other rows are drawn */
  table-layout: fixed;
}
.head {
  position: sticky;
  inset-block-start: 0;
  z-index: var(--z-sticky);
}
/* The selection stays in sight instead */
.sheet--selecting .head {
  position: static;
}
.head .cell {
  height: var(--control-lg);
  border-bottom: var(--line-thin) solid var(--color-border);
  background: var(--color-surface-strip);
  font-size: var(--text-sm);
  font-weight: var(--weight-semibold);
  text-align: start;
}
.space {
  padding: 0;
}
@container sheet (max-width: 639px) {
  .head {
    display: none;
  }
}
</style>

<!-- The columns, for the headings and the rows alike -->
<style>
.table .cell {
  overflow: hidden;
  padding: 0 var(--space-2);
  text-overflow: ellipsis;
  white-space: nowrap;
}
.table .cell--select {
  width: var(--col-select);
  padding-inline: var(--space-4) var(--space-2);
  user-select: none;
}
.table .cell--name {
  width: auto;
}
.table .cell--type {
  width: var(--col-type);
}
.table .cell--from,
.table .cell--to {
  width: 15%;
}
.table .cell--state {
  width: var(--col-state);
}
.table .cell--size {
  width: var(--col-size-sm);
}
.table .cell--actions {
  width: calc(var(--col-actions) + var(--space-4) + var(--space-2));
  padding-inline: var(--space-2) var(--space-4);
}
.table--attention .cell--state {
  width: 32%;
}
.table--attention :is(.cell--to, .cell--size) {
  display: none;
}
@container sheet (max-width: 899px) {
  .table :is(.cell--type, .cell--from, .cell--to, .cell--size) {
    display: none;
  }
}
@container sheet (max-width: 639px) {
  .table .cell--state {
    display: none;
  }
  .table .cell--actions {
    width: calc(var(--control-md) + var(--space-4) + var(--space-2));
  }
}
</style>
