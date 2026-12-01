<script setup lang="ts">
import { computed } from 'vue'
import { clampPercent } from '../../lib/format'

// A progress bar: accent while running, grey while paused, red where it failed; a shimmer while the whole isn't known
const props = defineProps<{
  value: number | null
  label: string
  tone?: 'accent' | 'neutral' | 'danger'
}>()

const width = computed(() => (props.value === null ? null : clampPercent(props.value)))
</script>

<template>
  <div
    class="progress"
    role="progressbar"
    :aria-label="label"
    aria-valuemin="0"
    aria-valuemax="100"
    :aria-valuenow="width === null ? undefined : Math.floor(width)"
  >
    <div v-if="width === null" class="progress__fill progress__fill--unknown" :class="`progress__fill--${tone ?? 'accent'}`" />
    <div v-else class="progress__fill" :class="`progress__fill--${tone ?? 'accent'}`" :style="{ transform: `scaleX(${width / 100})` }" />
  </div>
</template>

<style scoped>
.progress {
  position: relative;
  height: 6px;
  border-radius: var(--radius-full);
  background: var(--color-bg-muted);
  overflow: hidden;
}
.progress__fill {
  position: absolute;
  inset: 0;
  transform-origin: left;
  border-radius: var(--radius-full);
  transition: transform 400ms linear;
}
.progress__fill--accent {
  background: var(--color-accent);
}
.progress__fill--neutral {
  background: var(--color-text-subtle);
}
.progress__fill--danger {
  background: var(--color-danger);
}
.progress__fill--unknown {
  width: 30%;
  right: auto;
  animation: shimmer 1.4s var(--ease-out) infinite;
}
@keyframes shimmer {
  from {
    transform: translateX(-100%);
  }
  to {
    transform: translateX(340%);
  }
}
</style>
