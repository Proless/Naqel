<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { useSelection } from '../../composables/useSelection'
import { translatePlugin } from '../../i18n/plugins'
import { valueOf } from '../../lib/facts'
import { actionLooks, actionTitle, actionsFor, isPressed, rowName, type Pressed, type TableBlock, type TableCell, type TableColumn, type TableRow, type ViewAction } from '../../lib/views'
import RowMenu from '../common/RowMenu.vue'

// A plugin's table, such as a torrent's peers: a table where its sheet has room, and below that a row below another,
// its first cell the row's head and each other with its column's title. Numbers read as facts of their kind do, at the
// end of their cells; a text in its plugin's words where it has them. Its title shows unless it's alone in its group,
// whose title says it. A row's picture, such as a found video's, is at the start of its head; in a page's view
// (`prefix`, the key its words are under), its buttons are at its end, the first as one and the others in a menu, each
// named for screen readers with the row's head, as there's one on every row. Where the plugin takes several rows at once,
// each has a box, and above them are all of them to select and, for those selected, the same buttons. One that copies is
// left out where there's nothing to copy.
const props = withDefaults(
  defineProps<{ block: TableBlock; pluginId: string | null; titled?: boolean; prefix?: string | null; pressing?: Pressed | null }>(),
  { titled: false, prefix: null, pressing: null },
)
const emit = defineEmits<{ press: [action: ViewAction, rows: string[]] }>()
const { t } = useI18n()

const key = computed(() => `tables.${props.block.key}`)
const title = computed(() => translatePlugin(props.pluginId, `${key.value}.title`, props.block.title))
const columns = computed(() =>
  props.block.columns.map((column) => ({ ...column, shown: translatePlugin(props.pluginId, `${key.value}.columns.${column.key}.title`, column.title), numeric: column.kind !== 'Text' && column.kind !== 'Time', whole: column.kind === 'Time' })),
)
const empty = computed(() => (props.block.empty ? translatePlugin(props.pluginId, `${key.value}.empty`, props.block.empty) : t('views.table.empty')))

const actions = computed(() => (props.prefix === null ? [] : props.block.actions))
const imageOf = (row: TableRow) => (row.image && row.imageType ? `data:${row.imageType};base64,${String(row.image)}` : null)
const pictured = computed(() => props.block.rows.some((row) => imageOf(row) !== null))
const titleOf = (action: ViewAction) => actionTitle(props.pluginId, props.prefix!, action)
const actionLabel = (action: ViewAction, row: TableRow) => t('views.table.rowAction', { action: titleOf(action), row: rowName(row) })
const menuOf = (row: TableRow): DropdownMenuItem[] =>
  actionsFor(actions.value, [row]).slice(1).map((action) => ({
    label: titleOf(action),
    color: action.kind === 'Danger' ? 'error' : undefined,
    disabled: props.pressing != null,
    onSelect: () => emit('press', action, [row.id]),
  }))

const selectable = computed(() => props.block.selectable && actions.value.length > 0)
const { selected, all, toggle, selectAll, clear } = useSelection(() => (selectable.value ? props.block.rows.map((row) => row.id) : []))
// A click on a box says only that it changed, so whether Shift was held, for all up to it, is kept from the click itself
let range = false
const selectedRows = computed(() => props.block.rows.filter((row) => selected.value.has(row.id)))
const onBox = (event: MouseEvent): void => void (range = event.shiftKey)

const known = (cell: TableCell | undefined) => cell != null && (cell.number != null || (cell.text != null && cell.text !== ''))
const cellText = (column: TableColumn, cell: TableCell) => valueOf(column.kind, cell.number, cell.text, props.pluginId, `${key.value}.columns.${column.key}.values`)
</script>

<template>
  <div class="view-table" :data-table="block.key">
    <p v-if="block.rows.length === 0" class="view-table__empty">
      <span v-if="titled" class="view-table__title">{{ title }}</span>
      {{ empty }}
    </p>
    <span v-if="titled && selectable && block.rows.length > 0" class="view-table__title" aria-hidden="true">{{ title }}</span>
    <div v-if="selectable && block.rows.length > 0" class="view-table__selection" role="group" :aria-label="title" data-testid="selection">
      <UCheckbox :model-value="all" :label="t('views.table.selectAll', { count: block.rows.length })" @update:model-value="all === true ? clear() : selectAll()" />
      <span class="view-table__selected" aria-live="polite">{{ selected.size > 0 ? t('views.table.selected', { count: selected.size }) : '' }}</span>
      <span v-if="selected.size > 0" class="view-table__buttons">
        <AppButton
          v-for="action in actionsFor(actions, selectedRows)"
          :key="action.key"
          type="button"
          size="sm"
          :kind="action.kind === 'Danger' ? 'danger-quiet' : actionLooks[action.kind]"
          :loading="isPressed(pressing, action.key, selected)"
          :disabled="pressing != null"
          :data-action="action.key"
          @click="emit('press', action, selectedRows.map((row) => row.id))"
        >
          {{ titleOf(action) }}
        </AppButton>
      </span>
    </div>
    <div v-if="block.rows.length > 0" class="view-table__rows">
      <table class="view-table__table" :class="{ 'view-table__table--pictured': pictured, 'view-table__table--selectable': selectable }">
        <caption :class="titled && !selectable ? 'view-table__title' : 'sr-only'">{{ title }}</caption>
        <thead>
          <tr>
            <th v-if="selectable" scope="col" class="view-table__select"><span class="sr-only">{{ t('views.table.select') }}</span></th>
            <th v-for="(column, index) in columns" :key="column.key" scope="col" :class="{ 'view-table__number': column.numeric, 'view-table__first': index === 0 }">{{ column.shown }}</th>
            <th v-if="actions.length > 0" scope="col" class="view-table__actions"><span class="sr-only">{{ t('views.table.actions') }}</span></th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="row in block.rows" :key="row.id" :data-row="row.id" :class="{ 'view-table__row--selected': selected.has(row.id) }">
            <!-- The whole cell selects, as its box is small; with Shift, nothing between is selected as text -->
            <td v-if="selectable" class="view-table__select" @mousedown.shift.prevent @click.capture="onBox" @click.self="toggle(row.id, range)">
              <UCheckbox :model-value="selected.has(row.id)" :aria-label="t('views.table.selectRow', { row: rowName(row) })" @update:model-value="toggle(row.id, range)" />
            </td>
            <td
              v-for="(column, index) in columns"
              :key="column.key"
              :data-label="column.shown"
              :data-column="column.key"
              :class="{ 'view-table__number': column.numeric, 'view-table__whole': column.whole, 'view-table__none': !known(row.cells[index]), 'view-table__first': index === 0, numeric: column.numeric }"
            >
              <span v-if="index === 0 && imageOf(row)" class="view-table__head">
                <img :src="imageOf(row)!" alt="" class="view-table__image" />
                <bdi v-if="known(row.cells[0])">{{ cellText(column, row.cells[0]!) }}</bdi>
              </span>
              <template v-else-if="known(row.cells[index])">
                <bdi v-if="!column.numeric">{{ cellText(column, row.cells[index]!) }}</bdi>
                <template v-else>{{ cellText(column, row.cells[index]!) }}</template>
              </template>
              <template v-else>
                <span aria-hidden="true" class="view-table__unknown">–</span><span class="sr-only">{{ t('views.table.unknown') }}</span>
              </template>
            </td>
            <td v-if="actions.length > 0" class="view-table__actions">
              <span class="view-table__buttons">
                <AppButton
                  v-for="action in actionsFor(actions, [row]).slice(0, 1)"
                  :key="action.key"
                  type="button"
                  size="sm"
                  :kind="actionLooks[action.kind]"
                  :loading="pressing != null && pressing.rows.length === 1 && pressing.rows[0] === row.id"
                  :disabled="pressing != null"
                  :aria-label="actionLabel(action, row)"
                  :data-action="action.key"
                  @click="emit('press', action, [row.id])"
                >
                  {{ titleOf(action) }}
                </AppButton>
                <RowMenu v-if="actionsFor(actions, [row]).length > 1" size="sm" :label="t('views.table.more', { row: rowName(row) })" :items="menuOf(row)" />
              </span>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>

<style scoped>
.view-table {
  container-type: inline-size;
  min-width: 0;
}
.view-table__rows {
  overflow-x: auto;
}
/* What's selected and what to do with it stays in sight while the page scrolls */
.view-table__selection {
  position: sticky;
  inset-block-start: 0;
  z-index: var(--z-sticky);
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2) var(--space-4);
  min-height: var(--strip-height);
  padding: var(--space-2);
  background: var(--color-surface-raised);
}
.view-table__selected {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.view-table__selection .view-table__buttons {
  flex-wrap: wrap;
  margin-inline-start: auto;
}
.view-table__title {
  font-size: var(--text-sm);
  font-weight: var(--weight-semibold);
  color: var(--color-text);
  text-align: start;
  margin-bottom: var(--space-2);
}
/* An empty table's title is a line of its own, as one's whose rows can be selected is, above the bar for those; any other's
   is its caption, above its head */
span.view-table__title {
  display: block;
}
.view-table__table caption {
  caption-side: top;
}
.view-table__empty {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.view-table__table {
  width: 100%;
  border-collapse: collapse;
  font-size: var(--text-xs);
}
.view-table__table th {
  color: var(--color-text-muted);
  font-weight: var(--weight-medium);
  text-align: start;
  padding: var(--space-1) var(--space-2);
  border-bottom: var(--line-thin) solid var(--color-border);
  white-space: nowrap;
}
.view-table__table td {
  padding: var(--space-1-5) var(--space-2);
  border-bottom: var(--line-thin) solid var(--color-border);
  vertical-align: baseline;
}
/* The row's head, such as an address, breaks where it must; the other texts between words */
.view-table__table td.view-table__first {
  overflow-wrap: anywhere;
}
.view-table__table th:first-child,
.view-table__table td:first-child {
  padding-inline-start: 0;
}
.view-table__table th:last-child,
.view-table__table td:last-child {
  padding-inline-end: 0;
}
.view-table__table .view-table__number {
  text-align: end;
  white-space: nowrap;
}
.view-table__whole {
  white-space: nowrap;
}
.view-table__table--selectable td {
  vertical-align: middle;
}
.view-table__table .view-table__select,
.view-table__table--selectable th:first-child,
.view-table__table--selectable td:first-child {
  width: var(--col-select);
  padding-inline: var(--space-2);
}
.view-table__row--selected td {
  background: var(--color-accent-strip);
}
.view-table__unknown {
  color: var(--color-text-muted);
}
/* A row's picture beside its head, which starts at the picture's top, as the other cells do */
.view-table__table--pictured td {
  vertical-align: top;
}
.view-table__head {
  display: flex;
  align-items: flex-start;
  gap: var(--space-3);
}
.view-table__image {
  flex: none;
  width: var(--row-thumbnail-width);
  aspect-ratio: 16 / 9;
  object-fit: cover;
  border-radius: var(--radius-sm);
}
.view-table__table .view-table__actions {
  width: 1%;
  white-space: nowrap;
}
.view-table__buttons {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
}

/* Narrow, a row below another: its first cell its head, the others each with its column's title */
@container (max-width: 479px) {
  .view-table__table thead {
    display: none;
  }
  .view-table__table tbody tr {
    display: grid;
    /* Two beside each other at least */
    grid-template-columns: repeat(auto-fill, minmax(min(var(--fact-min-width), calc(50% - var(--space-2))), 1fr));
    gap: var(--space-1) var(--space-4);
    padding: var(--space-2) 0;
    border-bottom: var(--line-thin) solid var(--color-border);
  }
  .view-table__table td,
  .view-table__table td:first-child,
  .view-table__table td:last-child {
    padding: 0;
    border: 0;
  }
  .view-table__table td.view-table__first {
    grid-column: 1 / -1;
    font-size: var(--text-sm);
  }
  .view-table__table td.view-table__none:not(.view-table__first) {
    display: none;
  }
  /* The box at the row's start, beside all of it */
  .view-table__table--selectable tbody tr {
    position: relative;
    padding-inline: var(--col-select) var(--space-2);
  }
  .view-table__table--selectable td.view-table__select {
    position: absolute;
    inset-block: 0;
    inset-inline-start: 0;
    width: var(--col-select);
    padding: var(--space-2);
  }
  .view-table__row--selected {
    background: var(--color-accent-strip);
  }
  .view-table__row--selected td {
    background: none;
  }
  .view-table__table td.view-table__actions {
    grid-column: 1 / -1;
    width: auto;
  }
  .view-table__buttons {
    justify-content: flex-start;
  }
  .view-table__table td:not(.view-table__select, .view-table__first, .view-table__actions)::before {
    content: attr(data-label);
    display: block;
    color: var(--color-text-muted);
    font-family: var(--font-body);
    font-size: var(--text-xs);
    font-stretch: normal;
    letter-spacing: normal;
  }
  .view-table__table .view-table__number {
    text-align: start;
  }
}
</style>
