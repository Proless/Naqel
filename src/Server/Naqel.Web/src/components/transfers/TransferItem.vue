<script setup lang="ts">
import { computed } from 'vue'
import type { TransferInfo } from '../../api/client'
import { typeOf } from '../../lib/transfers'
import { useTransferActions } from '../../composables/useTransferActions'

// A transfer's row in a list, whatever it shows of it: a click on it opens its details, except on its own controls, and
// it's marked while they're open
const props = defineProps<{ transfer: TransferInfo }>()
const actions = useTransferActions()
const shown = computed(() => actions.shown.value?.id === props.transfer.id)

function onClick(event: MouseEvent): void {
  if (!(event.target as HTMLElement).closest('button, a, input, [role="menuitem"]')) actions.open(props.transfer.id)
}
</script>

<template>
  <li class="item" :class="{ 'item--shown': shown }" :aria-current="shown || undefined" :data-transfer="transfer.id" :data-state="transfer.state" :data-type="typeOf(transfer)" @click="onClick">
    <slot />
  </li>
</template>

<style scoped>
.item {
  position: relative;
  padding-inline: var(--space-4);
  cursor: pointer;
  transition: background-color var(--duration-fast) var(--ease-out);
}
.item:not(:first-child)::before {
  position: absolute;
  inset-block-start: 0;
  inset-inline: var(--space-4);
  border-top: var(--line-thin) solid var(--color-divider);
  content: '';
}
.item:hover {
  background: color-mix(in srgb, var(--color-accent-strip) 50%, transparent);
}
.item--shown,
.item--shown:hover {
  background: var(--color-accent-strip);
}
</style>
