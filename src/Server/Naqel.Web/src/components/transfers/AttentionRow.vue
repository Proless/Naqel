<script setup lang="ts">
import type { TransferInfo } from '../../api/client'
import { useTransfer } from '../../composables/useTransfer'
import { attentionIcon } from '../../lib/groups'
import TransferButtons from './TransferButtons.vue'
import TransferItem from './TransferItem.vue'
import TransferName from './TransferName.vue'
import TransferTypeLabel from './TransferTypeLabel.vue'

// A transfer that needs the user: why, and what to do about it
const props = defineProps<{ transfer: TransferInfo }>()
const { name, typeText, typeIcon, attention, main, menu, open } = useTransfer(() => props.transfer)
</script>

<template>
  <TransferItem :transfer="transfer">
    <div class="attention">
      <UIcon :name="attentionIcon(transfer)" class="attention__icon" aria-hidden="true" />
      <div class="attention__body">
        <div class="attention__text">
          <TransferName :name="name" class="attention__name" @open="open" />
          <p class="attention__why">
            <TransferTypeLabel :text="typeText" :icon="typeIcon" class="attention__type" />
            <span class="attention__reason">{{ attention }}</span>
          </p>
        </div>
        <TransferButtons :name="name" :main="main" :menu="menu" />
      </div>
    </div>
  </TransferItem>
</template>

<style scoped>
.attention {
  display: flex;
  align-items: flex-start;
  gap: var(--space-3);
  padding-block: var(--space-3);
}
.attention__icon {
  flex: none;
  margin-top: var(--space-2);
  color: var(--color-danger);
  font-size: var(--text-xl);
}
/* The buttons go below what they leave too little room for */
.attention__body {
  display: flex;
  flex: 1;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--space-2) var(--space-4);
  min-width: 0;
}
.attention__text {
  display: flex;
  flex: 1 1 var(--card-min-width);
  flex-direction: column;
  min-width: 0;
}
.attention__name {
  font-size: var(--text-base);
}
.attention__why {
  display: flex;
  gap: var(--space-2);
  color: var(--color-text-muted);
  font-size: var(--text-sm);
}
.attention__type {
  align-self: flex-start;
}
.attention__reason {
  min-width: 0;
  overflow-wrap: anywhere;
}
@container sheet (max-width: 639px) {
  .attention__type {
    display: none;
  }
}
</style>
