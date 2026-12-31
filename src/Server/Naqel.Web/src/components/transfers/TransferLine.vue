<script setup lang="ts">
import { computed } from 'vue'
import type { TransferInfo } from '../../api/client'
import { useTransfer } from '../../composables/useTransfer'
import { absoluteTime, amountParts, bytes } from '../../lib/format'
import ProgressLine from '../common/ProgressLine.vue'
import TransferButtons from './TransferButtons.vue'
import TransferItem from './TransferItem.vue'
import TransferName from './TransferName.vue'
import TransferRoute from './TransferRoute.vue'

// A transfer on one line: one that waits for its turn or is over, with where it stands and how big it is, or one of many in
// progress, with its progress, how fast and how long is left
const props = defineProps<{ transfer: TransferInfo }>()
const { name, group, typeText, typeIcon, from, to, speed, left, status, held, failure, done, bar, main, menu, open } = useTransfer(() => props.transfer)
const running = computed(() => group.value === 'in-progress')
const speedParts = computed(() => amountParts(speed.value))
const whole = computed(() => {
  const { transferred, total } = props.transfer.progress
  return total === null && transferred === 0 ? '' : bytes(total ?? transferred)
})
// What there's no room for on the line: why it waits, or when exactly it completed
const more = computed(() => (held.value ? failure.value : done.value && props.transfer.completed ? absoluteTime(new Date(props.transfer.completed)) : undefined))
</script>

<template>
  <TransferItem :transfer="transfer">
    <div class="line" :class="{ 'line--running': running }">
      <span class="line__type" role="img" :aria-label="typeText" :title="typeText"><UIcon :name="typeIcon" aria-hidden="true" /></span>
      <TransferName :name="name" class="line__name" @open="open" />
      <TransferRoute :from="from" :to="to" class="line__route" />
      <template v-if="running">
        <ProgressLine v-if="bar" v-bind="bar" :label="name" class="line__bar" />
        <div class="line__state">
          <span v-if="speed" class="line__speed"><bdi>{{ speedParts[0] }}<span class="line__unit">&nbsp;{{ speedParts[1] }}</span></bdi></span>
          <span v-else class="line__status">{{ status }}</span>
          <span class="line__left">{{ left }}</span>
        </div>
      </template>
      <template v-else>
        <div class="line__state">
          <ProgressLine v-if="bar && !held" v-bind="bar" size="sm" :label="name" class="line__part" />
          <component :is="done && transfer.completed ? 'time' : 'span'" class="line__where" :datetime="done ? (transfer.completed ?? undefined) : undefined" :title="more">{{ status }}</component>
        </div>
        <span class="line__size">{{ whole }}</span>
      </template>
      <TransferButtons class="line__buttons" :name="name" :main="main" :menu="menu" />
    </div>
  </TransferItem>
</template>

<style scoped>
.line {
  display: grid;
  grid-template-columns: var(--icon-lg) minmax(0, 5fr) minmax(0, 4fr) var(--col-state) var(--col-size-sm) var(--col-actions);
  align-items: center;
  gap: var(--space-4);
  min-height: var(--row-height-sm);
  padding-block: var(--space-1);
}
.line--running {
  grid-template-columns: var(--icon-lg) minmax(0, 5fr) minmax(0, 4fr) var(--col-progress) var(--col-state) var(--col-actions);
}
.line__type {
  display: inline-flex;
  color: var(--color-text-muted);
  font-size: var(--icon-md);
}
.line__route {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.line__state {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  min-width: 0;
  font-size: var(--text-sm);
  white-space: nowrap;
}
.line--running .line__state {
  justify-content: space-between;
}
.line__part {
  flex: none;
  width: var(--progress-width-sm);
}
.line__where {
  overflow: hidden;
  text-overflow: ellipsis;
}
.line__speed {
  font-size: var(--text-md);
  font-weight: var(--weight-bold);
}
.line__unit {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
  font-weight: var(--weight-regular);
}
.line__status {
  color: var(--color-accent-strong);
}
.line__size {
  color: var(--color-text-muted);
  white-space: nowrap;
}
@container sheet (max-width: 899px) {
  .line {
    grid-template-columns: var(--icon-lg) minmax(0, 1fr) var(--col-state) var(--col-actions);
  }
  .line--running {
    grid-template-columns: var(--icon-lg) minmax(0, 1fr) var(--col-size) var(--col-state) var(--col-actions);
  }
  .line__route,
  .line__size {
    display: none;
  }
}
/* On a phone: where it stands below the name, and one in progress with its bar below that */
@container sheet (max-width: 639px) {
  .line,
  .line--running {
    grid-template-columns: var(--icon-lg) minmax(0, 1fr) auto;
    gap: 0 var(--space-3);
    padding-block: var(--space-2);
  }
  .line__type {
    grid-area: 1 / 1 / span 2;
  }
  .line__name {
    grid-area: 1 / 2;
  }
  .line__state {
    grid-area: 2 / 2;
    color: var(--color-text-muted);
  }
  .line--running .line__state {
    justify-content: flex-start;
  }
  .line__bar {
    grid-area: 3 / 1 / auto / -1;
    margin-top: var(--space-1);
  }
  .line__buttons {
    grid-area: 1 / 3 / span 2;
  }
}
</style>
