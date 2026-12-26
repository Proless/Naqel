<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useLanguage } from '../../composables/useLanguage'
import { bytes, relativeTime } from '../../lib/format'
import { SPEEDS_FOR, speedAt, speedPoints } from '../../lib/speeds'
import { useSpeeds } from '../../stores/speeds'

// How fast all transfers together went over the last five minutes, now at the line's end; the pointer on it says how fast
// at that time
const speeds = useSpeeds()
const { t } = useI18n()
const { dir } = useLanguage()
const width = 150
const height = 28

// Drawn anew with each speed that comes
const now = computed(() => (speeds.all, speeds.now()))
const points = computed(() => speedPoints(speeds.all, now.value, width, height - 2).map(({ x, y }) => `${x} ${y + 1}`))
const line = computed(() => `M${points.value.join('L')}`)

const at = ref<number | null>(null)
const pointed = computed(() => {
  if (at.value === null) return null
  const time = now.value - SPEEDS_FOR * (1 - at.value)
  return {
    text: t('units.perSecond', { size: bytes(speedAt(speeds.all, time)) }),
    when: relativeTime(new Date(time), new Date(now.value)),
    start: `${at.value * 100}%`,
  }
})
function onMove(event: PointerEvent): void {
  const box = (event.currentTarget as HTMLElement).getBoundingClientRect()
  const share = Math.min(1, Math.max(0, (event.clientX - box.left) / box.width))
  at.value = dir.value === 'rtl' ? 1 - share : share
}
</script>

<template>
  <div class="graph" @pointermove="onMove" @pointerleave="at = null">
    <svg class="graph__drawn rtl:-scale-x-100" :viewBox="`0 0 ${width} ${height}`" preserveAspectRatio="none" role="img" :aria-label="t('transfers.speed.graph')">
      <path class="graph__area" :d="`${line}L${width} ${height}L0 ${height}Z`" />
      <path class="graph__line" :d="line" vector-effect="non-scaling-stroke" />
    </svg>
    <template v-if="pointed">
      <span class="graph__at" :style="{ insetInlineStart: pointed.start }" aria-hidden="true" />
      <span class="graph__said" :style="{ insetInlineStart: pointed.start }"><span class="graph__speed"><bdi>{{ pointed.text }}</bdi></span> {{ pointed.when }}</span>
    </template>
  </div>
</template>

<style scoped>
.graph {
  position: relative;
  width: var(--graph-width);
  height: var(--graph-height);
}
.graph__drawn {
  display: block;
  width: 100%;
  height: 100%;
}
.graph__area {
  fill: var(--color-moving);
  fill-opacity: 0.16;
}
.graph__line {
  fill: none;
  stroke: var(--color-moving);
  stroke-width: 2;
  stroke-linejoin: round;
}
.graph__at {
  position: absolute;
  inset-block: 0;
  border-inline-start: var(--line-thin) solid var(--color-text-muted);
}
/* What's drawn at the pointer isn't what it points at */
.graph__at,
.graph__said {
  pointer-events: none;
}
.graph__said {
  position: absolute;
  inset-block-start: 100%;
  z-index: var(--z-sticky);
  padding: var(--space-1) var(--space-2);
  border-radius: var(--radius-sm);
  background: var(--color-inverted);
  color: var(--color-on-accent);
  font-size: var(--text-xs);
  white-space: nowrap;
  pointer-events: none;
}
.graph__speed {
  font-weight: var(--weight-semibold);
}
@container sheet (max-width: 899px) {
  .graph {
    width: var(--graph-width-sm);
  }
}
@container sheet (max-width: 639px) {
  .graph {
    display: none;
  }
}
</style>
