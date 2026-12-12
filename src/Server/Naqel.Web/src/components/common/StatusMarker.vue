<script setup lang="ts">
// A state, as a marker in the state's colour beside its word: the marker's shape is the design's (--marker-shape), and
// it turns while what it marks is still trying. Status colours are only for status, always with the word, which a
// narrow place may hide from sight, on a phone or always, but never from screen readers. Small, it sits in a list's
// row. A design decorates it as part-status (--sm when small, --<tone> by its tone).
withDefaults(
  defineProps<{
    tone: 'success' | 'warning' | 'danger' | 'info' | 'accent' | 'neutral'
    label: string
    turning?: boolean
    wordless?: 'phone' | 'always'
    size?: 'sm' | 'md'
  }>(),
  { turning: false, wordless: undefined, size: 'md' },
)
</script>

<template>
  <span class="part-status" :class="[`part-status--${tone}`, `part-status--${size}`, wordless && `part-status--wordless-${wordless}`]">
    <span class="part-status__marker" :class="{ 'part-status__marker--turning': turning }" aria-hidden="true" />
    <span class="part-status__word" :class="{ 'sr-only': wordless === 'always', 'max-sm:sr-only': wordless === 'phone' }">{{ label }}</span>
  </span>
</template>

<style scoped>
.part-status {
  display: inline-flex;
  align-items: center;
  gap: var(--space-1-5);
  padding-block: var(--space-0-5);
  padding-inline: var(--space-2) var(--space-3);
  border: var(--line-thin) solid currentColor;
  border-radius: var(--radius-full);
  font-size: var(--text-xs);
  font-weight: var(--weight-medium);
  white-space: nowrap;
}
.part-status--sm {
  flex: none;
  gap: var(--space-1);
  padding-block: var(--space-px);
  padding-inline: var(--space-1-5) var(--space-2);
  border-radius: var(--radius-sm);
  font-size: var(--text-2xs);
  letter-spacing: var(--tracking-label);
  line-height: 1.5;
}
.part-status--success {
  color: var(--color-success);
}
.part-status--warning {
  color: var(--color-warning);
}
.part-status--danger {
  color: var(--color-danger);
}
.part-status--info {
  color: var(--color-info);
}
.part-status--accent {
  color: var(--color-accent-strong);
}
.part-status--neutral {
  color: var(--color-text-muted);
}
.part-status__marker {
  flex: none;
  width: var(--mark-lg);
  height: var(--mark-lg);
  background: currentColor;
  clip-path: var(--marker-shape);
}
.part-status--sm .part-status__marker {
  width: var(--mark-md);
  height: var(--mark-md);
}
.part-status__marker--turning {
  animation: turn var(--duration-turn) linear infinite;
}
@keyframes turn {
  to {
    transform: rotate(360deg);
  }
}
.part-status--wordless-always {
  gap: 0;
  padding-inline: var(--space-2);
}
@media (max-width: 639px) {
  .part-status--wordless-phone {
    gap: 0;
    padding-inline: var(--space-2);
  }
}
</style>
