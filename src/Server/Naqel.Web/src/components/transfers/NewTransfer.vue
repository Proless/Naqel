<script setup lang="ts">
import { nextTick, ref, watch } from 'vue'
import { useNewTransfer } from '../../stores/new-transfer'
import NewTransferBar from './NewTransferBar.vue'
import NewTransferPanel from './NewTransferPanel.vue'

// New, in the page: a bar to start from (bar), where the page has one, and the panel in its place once something is to be
// transferred, until it's added or closed
defineProps<{ bar?: boolean }>()
const draft = useNewTransfer()
const start = ref<{ focus(): void } | null>(null)

// Closed, the keyboard goes on from its button rather than from the start of the page
watch(() => draft.open, async (isOpen) => {
  if (isOpen) return
  await nextTick()
  if (document.activeElement === document.body) start.value?.focus()
})
</script>

<template>
  <NewTransferPanel v-if="draft.open" />
  <NewTransferBar v-else-if="bar" ref="start" />
</template>
