<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { translatePlugin } from '../../i18n/plugins'
import { valueOf } from '../../lib/facts'
import type { TableBlock, TableCell, TableColumn } from '../../lib/views'

// A plugin's table, such as a torrent's peers: a table where its sheet has room, and below that a row below another,
// its first cell the row's head and each other with its column's title. Numbers read as facts of their kind do, at the
// end of their cells; a text in its plugin's words where it has them. Its title shows unless it's alone in its group,
// whose title says it.
// Parts: part-view-table
const props = defineProps<{ block: TableBlock; pluginId: string | null; titled?: boolean }>()
const { t } = useI18n()

const key = computed(() => `tables.${props.block.key}`)
const title = computed(() => translatePlugin(props.pluginId, `${key.value}.title`, props.block.title))
const columns = computed(() =>
  props.block.columns.map((column) => ({ ...column, shown: translatePlugin(props.pluginId, `${key.value}.columns.${column.key}.title`, column.title), numeric: column.kind !== 'Text' })),
)
const empty = computed(() => (props.block.empty ? translatePlugin(props.pluginId, `${key.value}.empty`, props.block.empty) : t('views.table.empty')))

const known = (cell: TableCell | undefined) => cell != null && (cell.number != null || (cell.text != null && cell.text !== ''))
const cellText = (column: TableColumn, cell: TableCell) => valueOf(column.kind, cell.number, cell.text, props.pluginId, `${key.value}.columns.${column.key}.values`)
</script>

<template>
  <div class="view-table part-view-table" :data-table="block.key">
    <p v-if="block.rows.length === 0" class="view-table__empty">
      <span v-if="titled" class="view-table__title">{{ title }}</span>
      {{ empty }}
    </p>
    <table v-else class="view-table__table">
      <caption :class="titled ? 'view-table__title' : 'sr-only'">{{ title }}</caption>
      <thead>
        <tr>
          <th v-for="column in columns" :key="column.key" scope="col" :class="{ 'view-table__number': column.numeric }">{{ column.shown }}</th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="row in block.rows" :key="row.id" :data-row="row.id">
          <td
            v-for="(column, index) in columns"
            :key="column.key"
            :data-label="column.shown"
            :data-column="column.key"
            :class="{ 'view-table__number': column.numeric, numeric: column.numeric }"
          >
            <template v-if="known(row.cells[index])">
              <bdi v-if="!column.numeric">{{ cellText(column, row.cells[index]!) }}</bdi>
              <template v-else>{{ cellText(column, row.cells[index]!) }}</template>
            </template>
            <template v-else>
              <span aria-hidden="true" class="view-table__unknown">–</span><span class="sr-only">{{ t('views.table.unknown') }}</span>
            </template>
          </td>
        </tr>
      </tbody>
    </table>
  </div>
</template>

<style scoped>
.view-table {
  container-type: inline-size;
  min-width: 0;
  overflow-x: auto;
}
.view-table__title {
  display: block;
  font-size: var(--text-sm);
  font-weight: var(--weight-semibold);
  color: var(--color-text);
  text-align: start;
  margin-bottom: var(--space-2);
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
.view-table__table td:first-child {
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
.view-table__unknown {
  color: var(--color-text-muted);
}

/* Narrow, a row below another: its first cell its head, the others each with its column's title */
@container (max-width: 479px) {
  .view-table__table thead {
    display: none;
  }
  .view-table__table tbody tr {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(var(--fact-min-width), 1fr));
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
  .view-table__table td:first-child {
    grid-column: 1 / -1;
    font-size: var(--text-sm);
  }
  .view-table__table td:not(:first-child)::before {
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
