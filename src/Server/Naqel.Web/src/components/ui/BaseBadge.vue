<script setup lang="ts">
import type { Tone } from '../../lib/format'

// A status pill: a soft background, the full colour for its text and dot, and always a word, never colour alone
defineProps<{ tone: Tone; dot?: boolean }>()
</script>

<template>
  <span class="badge" :class="`badge--${tone}`">
    <span v-if="dot" class="badge__dot" aria-hidden="true" />
    <slot />
  </span>
</template>

<style scoped>
.badge {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  height: 22px;
  padding: 0 var(--space-2);
  border-radius: var(--radius-full);
  font-size: var(--text-xs);
  font-weight: var(--weight-medium);
  white-space: nowrap;
}
.badge__dot {
  width: 6px;
  height: 6px;
  border-radius: var(--radius-full);
  background: currentColor;
}
.badge--neutral {
  background: var(--color-bg-muted);
  color: var(--color-text-muted);
}
.badge--accent {
  background: var(--color-accent-soft);
  color: var(--color-accent-strong);
}
.badge--success {
  background: var(--color-success-soft);
  color: var(--color-success);
}
.badge--warning {
  background: var(--color-warning-soft);
  color: var(--color-warning);
}
.badge--danger {
  background: var(--color-danger-soft);
  color: var(--color-danger);
}
</style>
