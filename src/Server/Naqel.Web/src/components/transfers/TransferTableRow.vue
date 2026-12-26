<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import type { JobInfo } from '../../api/client'
import { useTransfer } from '../../composables/useTransfer'
import { absoluteTime, bytes } from '../../lib/format'
import ProgressLine from '../common/ProgressLine.vue'
import TransferButtons from './TransferButtons.vue'
import TransferName from './TransferName.vue'

// A transfer in the table of its group, selected with its box, or with Shift with all from the last one to it. Every row is as
// high as the others, on one line, or on a phone on two: its name, and where it stands below it.
const props = defineProps<{ job: JobInfo; selected: boolean }>()
const emit = defineEmits<{ select: [range: boolean] }>()
const { t } = useI18n()
const { name, group, type, typeText, typeIcon, from, to, speed, left, status, waiting, failure, reason, done, bar, main, menu, shown, open } = useTransfer(() => props.job)

const running = computed(() => group.value === 'in-progress')
const state = computed(() => (group.value === 'attention' ? reason.value : running.value && speed.value ? speed.value : status.value))
// What there's no room for: all of why it needs attention or waits, how long is left, or when exactly it completed
const more = computed(() => {
  if (group.value === 'attention') return reason.value
  if (waiting.value) return failure.value
  if (running.value) return left.value || undefined
  return done.value && props.job.completed ? absoluteTime(new Date(props.job.completed)) : undefined
})
const size = computed(() => {
  const { transferred, total } = props.job.progress
  return total === null && transferred === 0 ? '' : bytes(total ?? transferred)
})

// A click on the box says only that it changed, so whether Shift was held is kept from the click itself
let range = false
const onBox = (event: MouseEvent): void => void (range = event.shiftKey)
const select = (): void => emit('select', range)

function onClick(event: MouseEvent): void {
  if (!(event.target as HTMLElement).closest('button, a, input, [role="menuitem"], .cell--select')) open()
}
</script>

<template>
  <tr
    class="row"
    :class="{ 'row--selected': selected, 'row--shown': shown }"
    :aria-current="shown || undefined"
    data-row
    :data-job="job.id"
    :data-state="job.state"
    :data-type="type"
    @click="onClick"
  >
    <!-- The whole cell selects, as its box is small; with Shift, nothing between is selected as text -->
    <td class="cell cell--select" @mousedown.shift.prevent @click.capture="onBox" @click.self="select">
      <UCheckbox :model-value="selected" :aria-label="t('transfers.table.select', { name })" @update:model-value="select" />
    </td>
    <td class="cell cell--name">
      <div class="name">
        <UIcon :name="typeIcon" class="name__type" aria-hidden="true" />
        <TransferName :name="name" @open="open" />
      </div>
      <span class="name__state">{{ state }}</span>
    </td>
    <td class="cell cell--type"><span class="type"><UIcon :name="typeIcon" class="type__icon" aria-hidden="true" />{{ typeText }}</span></td>
    <td class="cell cell--from" :title="from"><span class="place" dir="auto">{{ from }}</span></td>
    <td class="cell cell--to" :title="to"><span class="place" dir="auto">{{ to }}</span></td>
    <td class="cell cell--state" :title="more">
      <div class="state">
        <ProgressLine v-if="bar && !waiting && group !== 'attention'" :value="bar.value" :state="bar.state" size="sm" :label="name" class="state__bar" />
        <component :is="done && job.completed ? 'time' : 'span'" class="state__text" :datetime="done ? (job.completed ?? undefined) : undefined">{{ state }}</component>
      </div>
    </td>
    <td class="cell cell--size">{{ size }}</td>
    <td class="cell cell--actions"><TransferButtons :name="name" :main="main" :menu="menu" compact /></td>
  </tr>
</template>

<style scoped>
.row {
  height: var(--row-height-sm);
  cursor: pointer;
}
.row:hover .cell {
  background: color-mix(in srgb, var(--color-accent-strip) 50%, transparent);
}
.row--selected .cell,
.row--selected:hover .cell,
.row--shown .cell,
.row--shown:hover .cell {
  background: var(--color-accent-strip);
}
.cell {
  color: var(--color-text-muted);
}
.row:not(:last-child) .cell {
  border-bottom: var(--line-thin) solid var(--color-divider);
}
.cell--name {
  color: var(--color-text);
}
.name {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  min-width: 0;
}
.name__type {
  display: none;
  flex: none;
  color: var(--color-text-muted);
  font-size: var(--icon-md);
}
.name__state {
  display: none;
}
.type {
  display: flex;
  align-items: center;
  gap: var(--space-2);
}
.type__icon {
  flex: none;
  font-size: var(--icon-sm);
}
/* At the page's start, but one too long is shortened at its own end */
.place {
  display: block;
  overflow: hidden;
  width: fit-content;
  max-width: 100%;
  text-overflow: ellipsis;
}
.state {
  display: flex;
  align-items: center;
  gap: var(--space-3);
}
.state__bar {
  flex: none;
  width: var(--progress-width-sm);
}
.state__text {
  overflow: hidden;
  text-overflow: ellipsis;
}
@container sheet (max-width: 899px) {
  .name__type {
    display: inline-flex;
  }
}
@container sheet (max-width: 639px) {
  .row {
    height: var(--row-height);
  }
  .name__state {
    display: block;
    overflow: hidden;
    color: var(--color-text-muted);
    font-size: var(--text-sm);
    text-overflow: ellipsis;
  }
  .name__type {
    font-size: var(--icon-sm);
  }
}
</style>
