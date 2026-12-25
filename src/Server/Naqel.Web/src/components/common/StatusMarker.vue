<script setup lang="ts">
// A state, as a dot in the state's colour beside its word, the dot pulsing while what it marks goes on. Status colours
// are only for status, always with the word.
withDefaults(
  defineProps<{
    tone: 'success' | 'warning' | 'danger' | 'info' | 'accent' | 'neutral'
    label: string
    busy?: boolean
  }>(),
  { busy: false },
)
</script>

<template>
  <span class="marker" :class="[`marker--${tone}`, { 'marker--busy': busy }]">
    <span class="marker__dot" aria-hidden="true" />
    {{ label }}
  </span>
</template>

<style scoped>
.marker {
  --marker-color: var(--color-text-subtle);
  --marker-word: var(--color-text-muted);

  display: inline-flex;
  align-items: center;
  gap: var(--space-2);
  color: var(--marker-word);
  font-size: var(--text-sm);
  white-space: nowrap;
}
.marker--success {
  --marker-color: var(--color-moving);
}
.marker--accent {
  --marker-color: var(--color-moving);
  --marker-word: var(--color-accent-strong);
}
.marker--warning {
  --marker-color: var(--color-warning-icon);
  --marker-word: var(--color-warning);
}
.marker--danger {
  --marker-color: var(--color-danger);
  --marker-word: var(--color-danger);
}
.marker--info {
  --marker-color: var(--color-info);
  --marker-word: var(--color-info);
}
.marker__dot {
  flex: none;
  width: var(--mark-md);
  height: var(--mark-md);
  border-radius: var(--radius-full);
  background: var(--marker-color);
}
.marker--busy .marker__dot {
  animation: marker-pulse var(--duration-pulse) ease-in-out infinite;
}
@keyframes marker-pulse {
  50% {
    opacity: 0.35;
  }
}
</style>
