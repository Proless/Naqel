<script setup lang="ts">
import { computed } from 'vue'
import type { TransferInfo } from '../../api/client'
import { useTransfer } from '../../composables/useTransfer'
import { amountParts } from '../../lib/format'
import ProgressLine from '../common/ProgressLine.vue'
import TransferButtons from './TransferButtons.vue'
import TransferItem from './TransferItem.vue'
import TransferName from './TransferName.vue'
import TransferRoute from './TransferRoute.vue'
import TransferTypeLabel from './TransferTypeLabel.vue'

// A transfer in progress, with room for how it goes: where from and to, how fast, how long is left, how much of it is
// there, and its parts as its progress
const props = defineProps<{ transfer: TransferInfo }>()
const { name, typeText, typeIcon, from, to, facts, speed, left, size, status, bar, main, menu, open } = useTransfer(() => props.transfer)
const speedParts = computed(() => amountParts(speed.value))
</script>

<template>
  <TransferItem :transfer="transfer">
    <div class="running">
      <div class="running__what">
        <TransferName :name="name" class="running__name" @open="open" />
        <div class="running__route">
          <TransferTypeLabel :text="typeText" :icon="typeIcon" />
          <TransferRoute :from="from" :to="to" />
          <span v-if="facts" class="running__facts">{{ facts }}</span>
        </div>
      </div>
      <div class="running__now">
        <span v-if="speed" class="running__speed"><bdi>{{ speedParts[0] }}<span class="running__unit">&nbsp;{{ speedParts[1] }}</span></bdi></span>
        <span v-else class="running__status">{{ status }}</span>
        <span class="running__left">{{ left }}</span>
        <span class="running__size">{{ size }}</span>
      </div>
      <TransferButtons class="running__buttons" :name="name" :main="main" :menu="menu" />
      <ProgressLine v-if="bar" class="running__bar" v-bind="bar" :label="name" />
    </div>
  </TransferItem>
</template>

<style scoped>
.running {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto var(--col-actions);
  align-items: center;
  gap: var(--space-3) var(--space-4);
  padding-block: var(--space-3) var(--space-4);
}
.running__what {
  display: flex;
  flex-direction: column;
  gap: var(--space-0-5);
  min-width: 0;
}
.running__name {
  font-size: var(--text-base);
}
.running__route {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  min-width: 0;
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.running__facts {
  overflow: hidden;
  flex: 1 1 0;
  min-width: 0;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.running__now {
  display: grid;
  grid-template-columns: var(--col-speed) var(--col-left) var(--col-size);
  align-items: baseline;
  gap: var(--space-4);
  white-space: nowrap;
}
.running__speed {
  font-size: var(--text-lg);
  font-weight: var(--weight-bold);
}
.running__unit {
  color: var(--color-text-muted);
  font-size: var(--text-sm);
  font-weight: var(--weight-regular);
}
.running__status {
  color: var(--color-accent-strong);
}
.running__left {
  font-weight: var(--weight-medium);
}
.running__size {
  color: var(--color-text-muted);
}
.running__bar {
  grid-column: 1 / -1;
}
@container sheet (max-width: 899px) {
  .running__now {
    grid-template-columns: var(--col-speed) var(--col-left);
  }
  .running__size {
    display: none;
  }
}
/* On a phone: the name, how it goes and where to below each other */
@container sheet (max-width: 639px) {
  .running {
    grid-template-columns: minmax(0, 1fr) auto;
    row-gap: 0;
  }
  .running__what {
    display: contents;
  }
  .running__name {
    grid-area: 1 / 1;
  }
  .running__now {
    display: flex;
    gap: var(--space-2);
    grid-area: 2 / 1;
  }
  .running__speed {
    font-size: var(--text-md);
  }
  .running__route {
    grid-area: 3 / 1;
  }
  .running__facts {
    display: none;
  }
  .running__buttons {
    grid-area: 1 / 2 / span 3;
  }
  .running__bar {
    margin-top: var(--space-2);
  }
}
</style>
