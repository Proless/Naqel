<script setup lang="ts">
import { computed } from 'vue'

// How far something got, as a fine line: its share, or moving without one while that isn't known. Moving, paused or
// failed, in the accent, muted or the danger colour. A design decorates it as part-progress (--moving, --paused or
// --failed), with part-progress__track and part-progress__ink.
const props = defineProps<{ value: number | null; state: 'moving' | 'paused' | 'failed'; label: string }>()
const color = computed(() => ({ moving: 'primary', paused: 'neutral', failed: 'error' }) as const)
</script>

<template>
  <UProgress
    :model-value="value"
    class="part-progress"
    :class="`part-progress--${state}`"
    :color="color[props.state]"
    size="xs"
    :aria-label="label"
    :ui="{ base: 'part-progress__track', indicator: 'part-progress__ink' }"
  />
</template>

<style scoped>
.part-progress :deep(.part-progress__track) {
  height: var(--line-medium);
  border-radius: 0;
  background: var(--color-border);
}
.part-progress :deep(.part-progress__ink) {
  position: relative;
  border-radius: 0;
}
.part-progress--paused :deep(.part-progress__ink) {
  background: var(--color-text-subtle);
}
</style>
