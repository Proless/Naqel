<script setup lang="ts">
import { computed } from 'vue'

// How far something got, as a bar: its share, or moving without one while that isn't known. Moving, paused or failed,
// in the accent, muted or the danger colour.
const props = defineProps<{ value: number | null; state: 'moving' | 'paused' | 'failed'; label: string }>()
const inks = { moving: 'bg-(--color-moving)', paused: 'bg-(--color-text-subtle)', failed: 'bg-(--color-danger)' } as const
const ui = computed(() => ({ base: 'h-(--progress-height) bg-(--color-surface-muted)', indicator: inks[props.state] }))
</script>

<template>
  <UProgress :model-value="value" :aria-label="label" :ui="ui" />
</template>
