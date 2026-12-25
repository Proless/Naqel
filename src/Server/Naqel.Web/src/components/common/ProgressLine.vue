<script setup lang="ts">
import { computed } from 'vue'
import type { Segment } from '../../lib/parts'

// How far something got, as a bar: its share, or moving without one while that isn't known. Moving, paused or failed, in
// the accent, muted or the danger colour. With segments, it's in as many pieces, each as wide as it's big and as full as
// it got, such as the parts a transfer is moved in; the end of one that's moving is marked.
const props = withDefaults(
  defineProps<{ value: number | null; state: 'moving' | 'paused' | 'failed'; label: string; segments?: readonly Segment[]; size?: 'xs' | 'sm' | 'md' | 'lg' }>(),
  { segments: () => [], size: 'md' },
)
const pieces = computed(() =>
  props.segments.length > 0
    ? props.segments.map((segment) => ({ size: segment.size, share: segment.size > 0 ? (segment.transferred / segment.size) * 100 : 100 }))
    : [{ size: 1, share: props.value ?? 0 }],
)
</script>

<template>
  <div
    class="progress"
    :class="[`progress--${state}`, `progress--${size}`, { 'progress--unknown': value === null }]"
    role="progressbar"
    :aria-label="label"
    aria-valuemin="0"
    aria-valuemax="100"
    :aria-valuenow="value ?? undefined"
  >
    <span v-for="(piece, index) in pieces" :key="index" class="progress__piece" :style="{ flexGrow: piece.size }">
      <span class="progress__done" :class="{ 'progress__done--moving': state === 'moving' && piece.share > 0 && piece.share < 100 }" :style="value === null ? undefined : { inlineSize: `${piece.share}%` }" />
    </span>
  </div>
</template>

<style scoped>
.progress {
  --progress-ink: var(--color-moving);

  display: flex;
  gap: var(--progress-gap);
  width: 100%;
  height: var(--progress-height-md);
}
.progress--paused {
  --progress-ink: var(--color-text-subtle);
}
.progress--failed {
  --progress-ink: var(--color-danger);
}
.progress--xs {
  height: var(--progress-height-xs);
}
.progress--sm {
  height: var(--progress-height-sm);
}
.progress--lg {
  height: var(--progress-height-lg);
}
.progress__piece {
  display: flex;
  flex: 1 1 0;
  min-width: 0;
  overflow: hidden;
  border-radius: var(--progress-radius);
  background: var(--color-track);
}
.progress__done {
  border-radius: var(--progress-radius);
  background: var(--progress-ink);
  transition: inline-size var(--duration-slow) var(--ease-out);
}
.progress__done--moving {
  border-inline-end: var(--line-medium) solid var(--color-accent-strong);
}
/* How far isn't known: a stretch of it goes along the bar */
.progress--unknown .progress__done {
  inline-size: 35%;
  animation: progress-along var(--duration-pulse) ease-in-out infinite;
}
@keyframes progress-along {
  from {
    margin-inline-start: -35%;
  }
  to {
    margin-inline-start: 100%;
  }
}
@media (prefers-reduced-motion: reduce) {
  .progress--unknown .progress__done {
    inline-size: 100%;
    opacity: 0.45;
  }
}
</style>
