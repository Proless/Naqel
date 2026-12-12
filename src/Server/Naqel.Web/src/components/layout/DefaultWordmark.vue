<script setup lang="ts">
// Naqel's name and mark for a design without a wordmark of its own: an arrow down on the accent, and the name. Compact,
// it's smaller, for the header on a phone. The link around it names it, so all of it is hidden from screen readers.
defineProps<{ compact?: boolean }>()
</script>

<template>
  <span class="wordmark" :class="{ 'wordmark--compact': compact }" aria-hidden="true">
    <span class="wordmark__mark"><UIcon name="i-lucide-arrow-down" /></span>
    <span class="wordmark__name">Naqel</span>
  </span>
</template>

<style scoped>
.wordmark {
  display: flex;
  align-items: center;
  gap: var(--space-3);
  color: var(--color-text);
}
.wordmark__mark {
  display: grid;
  place-items: center;
  flex: none;
  width: var(--tile-md);
  height: var(--tile-md);
  border-radius: var(--radius-lg);
  background: var(--color-accent);
  color: var(--color-on-accent);
  font-size: var(--icon-lg);
}
:global(.part-nav) .wordmark__mark {
  background: var(--color-nav-accent);
  color: var(--color-nav);
}
.wordmark__name {
  font-family: var(--font-heading);
  font-size: var(--text-xl);
  font-weight: var(--weight-semibold);
  letter-spacing: var(--tracking-heading);
}
.wordmark--compact {
  gap: var(--space-2);
}
.wordmark--compact .wordmark__mark {
  width: var(--tile-sm);
  height: var(--tile-sm);
  font-size: var(--icon-md);
}
.wordmark--compact .wordmark__name {
  font-size: var(--text-lg);
}
</style>
